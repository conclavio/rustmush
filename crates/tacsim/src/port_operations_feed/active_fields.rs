//! The `active_fields` section of `port.operations`: the fields the reader has a part in, and the void
//! that is offered to them after one.

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{CanonicalId, Ctx, HookReadContext, ObjId, World};
use serde_json::{Value, json};

use super::{Counted, gate_json};
use crate::arena::PartyId;
use crate::arena::party::Mark;
use crate::field::commands::party_rows;
use crate::field::standing::offer_to;
use crate::field::{FieldBook, FieldLive, FieldUnit, crew, parties};
use crate::port::coop::name_of;
use crate::port::ship::is_crew_of;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, site_fields};
use crate::port_tick::Reads;

/// Whether `actor` is crew aboard the carrier of `row` now. The row's list is everyone who was aboard
/// at admission and is never rewritten, so alone it would also pass a captive, a passenger, and
/// someone who has since left her (B-545).
fn crew_aboard(reads: &impl Reads, live: &FieldLive, row: &FieldUnit, actor: ObjId) -> bool {
    let w = reads.world();
    row.aboard.contains(&actor)
        && crew::held(w, actor).is_none()
        && crew::inside(w, actor, row.unit)
        && (is_crew_of(w, actor, row.unit)
            || live
                .parties
                .iter()
                .find(|party| party.party == row.party)
                .is_some_and(|party| parties::on_roster(reads, party, actor)))
}

/// Who sits in `row`'s unit, as `+field` has it: the pilot whom the record names.
fn pilot_of(row: &FieldUnit) -> Option<ObjId> {
    row.pilot.as_ref().map(|(who, _)| *who)
}

/// **The party that `actor` reads of in `live`**, `None` for somebody with no part in the field.
/// `+field`'s own order: the party they lead now, by the operation's current roster and not by the
/// leader named at admission, then the unit they pilot. Crew aboard a carrier come last; `+field` has
/// no such case.
fn party_read_by(reads: &impl Reads, live: &FieldLive, actor: ObjId) -> Option<PartyId> {
    let units = || live.units.iter();
    parties::led_now(reads, live, actor).or_else(|| {
        units()
            .find(|row| pilot_of(row) == Some(actor))
            .or_else(|| units().find(|row| crew_aboard(reads, live, row, actor)))
            .map(|row| row.party)
    })
}

/// Everybody who has a part in `live`: those for whom [`party_read_by`] has an answer.
fn readers(reads: &impl Reads, live: &FieldLive) -> BTreeSet<ObjId> {
    let led = live
        .parties
        .iter()
        .filter_map(|party| parties::current_leader(reads, party));
    let flown = live.units.iter().filter_map(pilot_of);
    let aboard = live.units.iter().flat_map(|row| {
        let crew = |who: &&ObjId| crew_aboard(reads, live, row, **who);
        row.aboard.iter().filter(crew).copied()
    });
    led.chain(flown).chain(aboard).collect()
}

/// The parties of the field and the leader's marks on them, null to whoever leads none.
fn build_parties_json(reads: &impl Reads, site: &CanonicalId, actor: ObjId) -> Value {
    let rows = party_rows(reads, site, actor).map(|rows| {
        rows.into_iter()
            .map(|row| {
                let party = json!({
                    "party": row.party.letter().to_string(),
                    "is_own": row.own,
                    "mark": row.mark.map(|mark| match mark {
                        Mark::Hostile => "hostile",
                        Mark::Friendly => "friendly",
                    }),
                    "is_hostile_by_stance": row.standing,
                });
                merged(party, gate_json("mark", row.may_mark))
            })
            .collect::<Vec<_>>()
    });
    json!(rows)
}

/// **What `actor` is told of the field on `site`**, but for its clock, which runs: their own party and
/// its units, how many parties there are, and to a leader what they may know of the others.
fn build_field_json(
    reads: &impl Reads,
    site: &CanonicalId,
    live: &FieldLive,
    actor: ObjId,
) -> Option<Value> {
    let w = reads.world();
    let party = party_read_by(reads, live, actor)?;
    let units: Vec<Value> = live
        .units
        .iter()
        .filter(|row| row.party == party)
        .map(|row| {
            json!({
                "unit_id": row.unit.to_string(),
                "unit_name": name_of(w, row.unit),
                "is_pilot": pilot_of(row) == Some(actor),
                "is_aboard": row.aboard.contains(&actor),
                "arrived": row.arrived,
            })
        })
        .collect();
    let row = json!({
        "ordinal": live.field.ordinal,
        "opened_ic": live.opened_ic,
        "party": party.letter().to_string(),
        "party_count": live.parties.len(),
        "party_units": units,
        "parties": build_parties_json(reads, site, actor),
    });
    Some(merged(row, site_fields(w, Some(site))))
}

/// **What `+field/void` would cancel**, null when nothing is offered to the reader.
fn build_void_offer_json(w: &World, actor: ObjId) -> Value {
    let Some(offer) = offer_to(w, actor) else {
        return Value::Null;
    };
    let factions = w.module_state::<mush_faction::FactionState>();
    let is_staff = mush_faction::is_admin(w, actor);
    let effect = |effect: &mush_faction::StandingEffect| {
        let listed = factions
            .and_then(|state| Some((state, state.factions.get(&effect.faction)?)))
            .filter(|(state, faction)| state.faction_listed(actor, is_staff, faction));
        json!({
            "faction_name": listed.map(|(_, faction)| faction.name.as_str()),
            "delta": effect.delta,
        })
    };
    let changes: Vec<Value> = offer
        .own
        .iter()
        .map(|change| {
            let row = json!({
                "ordinal": change.ordinal,
                "party": change.party.to_string(),
                "effects": change.effects.iter().map(effect).collect::<Vec<_>>(),
            });
            merged(row, site_fields(w, Some(&change.site)))
        })
        .collect();
    let held = crew::refusal(w, actor, crew::Gate::Operate).map_or(Ok(()), Err);
    let row = json!({
        "change_count": offer.count,
        "changes": changes,
        "until_ic": offer.until_ic,
    });
    merged(row, gate_json("void", Some(held)))
}

/// **What each reader of a field was told last**, by site.
#[derive(Clone, Debug, Default)]
pub(super) struct FieldsTold(BTreeMap<CanonicalId, FieldTold>);

#[derive(Clone, Debug, Default)]
struct FieldTold {
    rows: BTreeMap<ObjId, Value>,
    /// Who has had a place in the field, kept until the site's record says that it is over.
    place: BTreeSet<ObjId>,
}

/// Who had a place in the field that is open at `site`.
pub(super) fn had_place(w: &World, site: &CanonicalId) -> BTreeSet<ObjId> {
    let told = w.module_state::<FieldsTold>();
    let told = told.and_then(|told| told.0.get(site));
    told.map(|told| told.place.clone()).unwrap_or_default()
}

/// The field at `site` is over, and those who had a place in it have been told.
pub(super) fn settled(w: &mut World, site: &CanonicalId) {
    if let Some(told) = w.module_state_mut::<FieldsTold>() {
        told.0.remove(site);
    }
}

/// **The field at `site` was written, or it is over.** Each reader is told when their own row is another
/// one now. That a unit of another party came, left or changed hands is no row of theirs, so they hear
/// nothing of it here.
pub(crate) fn field_written(ctx: &mut Ctx<'_>, site: &CanonicalId) {
    let hosted = ctx
        .w
        .module_state::<FieldBook>()
        .and_then(|book| book.hosted(site));
    let rows: BTreeMap<ObjId, Value> = hosted
        .into_iter()
        .flat_map(|hosted| {
            readers(ctx, &hosted.live).into_iter().filter_map(|who| {
                let row = build_field_json(ctx, site, &hosted.live, who)?;
                Some((who, row))
            })
        })
        .collect();
    let Some(fields) = ctx.w.module_state_mut::<FieldsTold>() else {
        return;
    };
    if rows.is_empty() && !fields.0.contains_key(site) {
        return;
    }
    let told = fields.0.entry(site.clone()).or_default();
    let changed: BTreeSet<ObjId> = told
        .rows
        .keys()
        .chain(rows.keys())
        .filter(|who| told.rows.get(who) != rows.get(who))
        .copied()
        .collect();
    let here: BTreeSet<ObjId> = rows.keys().copied().collect();
    let arrived: BTreeSet<ObjId> = here.difference(&told.place).copied().collect();
    told.place.extend(here);
    told.rows = rows;
    Counted::mark(ctx.w, |counted| &counted.active_fields, changed);
    Counted::mark(ctx.w, |counted| &counted.open_fields, arrived);
}

/// **A void is offered to `leader`, or they have taken it.**
pub(crate) fn void_changed(w: &mut World, leader: ObjId) {
    Counted::mark(w, |counted| &counted.active_fields, [leader]);
}

/// The fields the reader has a part in. An operation that does not read marks the list for every
/// reader alike: whose it is nobody can tell, and a mark for its own crew alone would tell a
/// stranger from them.
pub(super) fn build_active_fields_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Value {
    let mut out = Vec::new();
    let mut unreadable = false;
    let running = w.module_state::<FieldBook>().into_iter();
    for (site, hosted) in running.flat_map(FieldBook::running) {
        let live = &hosted.live;
        unreadable |= !parties::operations_read(ctx, live);
        if let Some(row) = ctx.and_then(|ctx| build_field_json(ctx, site, live, actor)) {
            out.push(merged(row, json!({ "at_field_ms": live.at_ms })));
        }
    }
    let list = marked(capped(out, NO_CAP, |row| row), unreadable);
    merged(
        list,
        json!({ "void_offer": build_void_offer_json(w, actor) }),
    )
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;

    use mush_core::ObjKind;
    use smol_str::SmolStr;

    use crate::detachment::sortie::{OperationId, SortieHandles};
    use crate::field::{FieldParty, PartyKey};
    use crate::port_feed_wire::test_rig::{
        commit, name_faults, rows, stage_lane, wired_world, with_ctx,
    };
    use crate::port_operations_feed::tests::{TestResult, pull};

    /// An operation `organizer` set up, its slots `crew`'s characters in units 901 and up. The first
    /// leads.
    pub(crate) fn operation_of(
        organizer: ObjId,
        carrier: ObjId,
        crew: &[ObjId],
    ) -> Result<crate::detachment::sortie::OperationRecord, Box<dyn std::error::Error>> {
        use mush_tactics::detachment::planning::{Plan, PlanId, PlannedController, SlotPlan};
        let mut slots = Vec::new();
        for (n, who) in (1_u16..).zip(crew) {
            slots.push(SlotPlan {
                slot: mush_tactics::detachment::roster::Slot::new(n)?,
                unit: Some(ObjId(900 + u32::from(n))),
                controller: PlannedController::Player { character: *who },
                role: None,
                mind: None,
            });
        }
        let plan = Plan {
            carrier,
            slots,
            npc_commander: None,
            financial_terms: None,
            work_point: None,
        };
        let began = mush_core::ClockStamp {
            clock: mush_core::ClockRef::WorldIc { generation: 1 },
            at: 1_000,
        };
        let mut roster = crate::detachment::activation::ActiveDetachment {
            schema: 1,
            organizer,
            draft: PlanId(1),
            detachment: 0,
            revision: 1,
            source_revision: 1,
            plan_hash: plan.material_hash()?,
            plan,
            duty: crate::detachment::crew::CrewDuty::Combat,
            npc_terms: std::collections::BTreeMap::new(),
            activated_at: began.clone(),
            closed_at: None,
        };
        roster.detachment = crate::detachment::activation::detachment_id(roster.reference())?;
        Ok(crate::detachment::sortie::OperationRecord {
            schema: 1,
            id: OperationId::of(&roster),
            roster,
            began,
            ended: None,
            flights: Vec::new(),
            command: None,
            orders: None,
        })
    }

    /// The field `operation` fights at Occator Rim from `carrier`, as it was admitted: under
    /// `leader`, with `aboard` in her.
    pub(crate) fn field_of(
        operation: &crate::detachment::sortie::OperationRecord,
        leader: ObjId,
        carrier: ObjId,
        aboard: Vec<ObjId>,
    ) -> Result<FieldLive, Box<dyn std::error::Error>> {
        let party = crate::arena::PartyId::nth(0).ok_or("party A")?;
        Ok(FieldLive {
            format: crate::field::record::FIELD_LIVE_FORMAT,
            field: crate::surface::site_record::FieldId {
                site: CanonicalId::new("occator_port")?,
                ordinal: 1,
            },
            opened_ic: 100,
            segment: 1,
            at_ms: 0,
            parties: vec![FieldParty {
                party,
                key: PartyKey::Operation {
                    operation: operation.id,
                },
                leader: Some(leader),
                stance_hostile: Vec::new(),
                director: false,
            }],
            units: vec![FieldUnit {
                unit: carrier,
                party,
                pilot: None,
                epoch: None,
                aboard,
                arrived: true,
                away: None,
            }],
            homes: Vec::new(),
            fire: None,
            owed_exits: Vec::new(),
            held: Vec::new(),
            tally: Vec::new(),
            carried: Vec::new(),
        })
    }

    /// Seat each of `seats` at a station of its name aboard `hull`.
    fn crew_stations(
        tw: &mut mush_testkit::TestWorld,
        hull: ObjId,
        seats: &[(&str, ObjId)],
    ) -> TestResult {
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: mush_core::GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(SmolStr::new(crate::store::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        let channels = BTreeSet::from([mush_core::ChannelId::new("comms").ok_or("a channel id")?]);
        for (name, who) in seats {
            let station = mush_sim::StationId::new(name).ok_or("a station id")?;
            mush_sim::declare_station(&mut ctx, hull, &station, name, &channels, None, 1)
                .map_err(|e| format!("the station: {e}"))?;
            mush_sim::commands::assign_station(&mut ctx, hull, &station, *who)
                .map_err(|e| format!("the seat: {e}"))?;
        }
        Ok(())
    }

    /// Write `who`'s crew record at `location`.
    fn crew_at(tw: &mut mush_testkit::TestWorld, who: ObjId, location: crew::CrewLocation) {
        crew::hold_for_tests(
            tw.world_mut(),
            crew::CrewRecord {
                format: crew::CREW_FORMAT,
                character: who,
                location,
                condition: crew::CrewCondition::Fit,
                at_ic: 50,
                organizer: None,
                extraction: None,
                treatment: None,
                resolve_permille: None,
            },
        );
    }

    /// How many fields `reader`'s client is shown.
    fn fields_shown(
        tw: &mut mush_testkit::TestWorld,
        reader: ObjId,
    ) -> Result<usize, Box<dyn std::error::Error>> {
        let frame = pull(tw, reader, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        Ok(rows(&frame["active_fields"])?.len())
    }

    /// **B-545**: a field's party is the one `+field` names. It follows the operation's current
    /// leader, not the one written at admission. Of the people aboard the carrier at admission, only
    /// crew who are still aboard are told anything: a captive is not, held, released or gone.
    #[test]
    fn a_fields_party_follows_its_leader_and_is_kept_from_a_captive() -> TestResult {
        let mut tw = wired_world();
        let old = tw.spawn_player("Old");
        let new = tw.spawn_player("New");
        let mate = tw.spawn_player("Mate");
        let gunner = tw.spawn_player("Gunner");
        let ashore = tw.spawn_player("Ashore");
        let captive = tw.spawn_player("Captive");
        let taken = tw.spawn_player("Taken");
        let passenger = tw.spawn_player("Passenger");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", ObjId(1), None)?;
        let dock = tw
            .world()
            .get(mate)
            .and_then(|o| o.location)
            .ok_or("a room")?;
        for who in [mate, gunner, captive, taken, passenger] {
            tw.world_mut().move_to(who, carrier)?;
        }
        // The mate and the one ashore hold stations; the gunner and the one taken hold slots.
        crew_stations(&mut tw, carrier, &[("mate", mate), ("purser", ashore)])?;
        let operation = operation_of(old, carrier, &[new, gunner, taken])?;
        let operations = tw
            .world()
            .module_state::<SortieHandles>()
            .ok_or("sortie handles")?
            .operations
            .clone();
        let aboard = vec![mate, gunner, ashore, captive, taken, passenger];
        let live = field_of(&operation, old, carrier, aboard)?;
        commit(&mut tw, &operations, &operation.id.clone(), operation)?;
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
        }
        let captured = crew::CrewLocation::Captured {
            carrier,
            captor: old,
            since_ic: 50,
        };
        for who in [captive, taken] {
            crew_at(&mut tw, who, captured.clone());
        }

        for (reader, parties, who) in [
            (new, 1, "the leader now"),
            (old, 0, "the leader replaced"),
            (mate, 1, "crew at a station aboard"),
            (gunner, 1, "crew of the operation aboard"),
            (ashore, 0, "crew who has left her"),
            (captive, 0, "a captive aboard"),
            (taken, 0, "a captive who holds a slot"),
            (passenger, 0, "a passenger"),
        ] {
            check_eq!((who, fields_shown(&mut tw, reader)?), (who, parties));
        }
        // Of the people aboard, those who are told of a change are those who read the row. The context
        // of a test reads no operation, so the two leaders and the slots are not asked about here.
        let site = CanonicalId::new("occator_port")?;
        with_ctx(&mut tw, |ctx| field_written(ctx, &site));
        let hints = [mate, ashore, captive, taken, passenger].map(|who| told(&tw, who));
        check_eq!(hints, [1, 0, 0, 0, 0]);
        // `+ship/release` leaves the captive aboard and `+sortie/extract` puts them in a port. The
        // row lists them through both.
        crew_at(
            &mut tw,
            captive,
            crew::CrewLocation::Carrier { hull: carrier },
        );
        check_eq!(fields_shown(&mut tw, captive)?, 0);
        let port = SmolStr::new_static("ceres_port");
        crew_at(&mut tw, captive, crew::CrewLocation::Port { port });
        tw.world_mut().move_to(captive, dock)?;
        check_eq!(fields_shown(&mut tw, captive)?, 0);
        // `+field` agrees about the two leaders.
        for (reader, stands) in [(new, true), (old, false)] {
            let events = tw.run(reader, "+field");
            let said = tw.seen_by(&events, reader).join("\n");
            check_eq!(said.contains(crate::field::NO_FIELD), !stands);
        }

        // B-552: when the operation does not read, nobody can tell who leads it. The leader has no
        // row, and the list says that it is not whole. It says the same to a stranger, so nothing in
        // it tells the two apart.
        let foreign = wired_world()
            .world()
            .module_state::<SortieHandles>()
            .cloned()
            .ok_or("sortie handles")?;
        *tw.world_mut()
            .module_state_mut::<SortieHandles>()
            .ok_or("sortie handles")? = foreign;
        for reader in [new, passenger] {
            let args = json!({ "sections": ["active_fields"] });
            let frame = pull(&mut tw, reader, args).ok_or("the feed answers")?;
            check_eq!(
                frame["active_fields"],
                json!({
                    "rows": [],
                    "total": null,
                    "truncated": false,
                    "record_unreadable": true,
                    "void_offer": null,
                })
            );
        }
        Ok(())
    }

    /// How often `active_fields` has changed for `who`.
    fn told(tw: &mush_testkit::TestWorld, who: ObjId) -> u64 {
        let counted = tw.world().module_state::<Counted>();
        counted.map_or(0, |counted| counted.active_fields.revision(tw.world(), who))
    }

    /// The one row of `active_fields` for `reader`, null when they have none.
    fn row_of(
        tw: &mut mush_testkit::TestWorld,
        reader: ObjId,
    ) -> Result<Value, Box<dyn std::error::Error>> {
        let args = json!({ "sections": ["active_fields"] });
        let frame = pull(tw, reader, args).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let rows = rows(&frame["active_fields"])?;
        check!(rows.len() < 2, "{frame}");
        Ok(rows.first().cloned().unwrap_or_default())
    }

    /// Host `live` as the one field of its site, and tell of it as the host's own writes do.
    fn write(tw: &mut mush_testkit::TestWorld, live: FieldLive) {
        let site = live.field.site.clone();
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
        }
        with_ctx(tw, |ctx| field_written(ctx, &site));
    }

    /// **The letters of a field and the marks on them go to the leader who made them, and to nobody
    /// else** (Q-CF-7): not to the other side, which is never told that it is marked, not to a pilot of
    /// the leader's own party, not to a captive or a stranger. And what one side does is no hint to the
    /// other.
    #[test]
    fn a_partys_marks_are_its_leaders_alone() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let [ada, bo, cy, dee, eve] =
            ["Ada", "Bo", "Cy", "Dee", "Eve"].map(|name| tw.spawn_player(name));
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", ObjId(1), None)?;
        tw.world_mut().move_to(dee, carrier)?;
        let captured = crew::CrewLocation::Captured {
            carrier,
            captor: bo,
            since_ic: 50,
        };
        crew_at(&mut tw, dee, captured.clone());
        let [a, b] = [0, 1].map(PartyId::nth);
        let (a, b) = (a.ok_or("party A")?, b.ok_or("party B")?);
        let party = |party, unit, leader, stance_hostile: Vec<PartyId>| FieldParty {
            party,
            key: PartyKey::Unit { unit },
            leader: Some(leader),
            stance_hostile,
            director: false,
        };
        let unit = |unit, party, pilot: Option<ObjId>, aboard: Vec<ObjId>| FieldUnit {
            unit,
            party,
            pilot: pilot.map(|who| (who, SmolStr::new_static("cockpit"))),
            epoch: None,
            aboard,
            arrived: false,
            away: None,
        };
        let operation = operation_of(ada, carrier, &[ada])?;
        let mut live = field_of(&operation, ada, carrier, Vec::new())?;
        // Ada leads A and Cy flies its second unit. Bo leads B, which stands hostile to A by a
        // declared stance and holds Dee captive.
        live.parties = vec![
            party(a, ObjId(901), ada, Vec::new()),
            party(b, carrier, bo, vec![a]),
        ];
        live.units = vec![
            unit(ObjId(901), a, Some(ada), Vec::new()),
            unit(ObjId(902), a, Some(cy), Vec::new()),
            unit(carrier, b, None, vec![dee]),
            unit(ObjId(904), b, None, Vec::new()),
        ];
        live.units.sort_by_key(|row| row.unit);
        let site = live.field.site.clone();
        write(&mut tw, live.clone());
        let everybody = [ada, bo, cy, dee, eve];
        check_eq!(everybody.map(|who| told(&tw, who)), [1, 1, 1, 0, 0]);

        let other = |party: &str, mark: Value, stance: bool| {
            json!({
                "party": party,
                "is_own": false,
                "mark": mark,
                "is_hostile_by_stance": stance,
                "can_mark": true,
                "mark_blocked_text": null,
            })
        };
        let own = |party: &str| {
            json!({
                "party": party,
                "is_own": true,
                "mark": null,
                "is_hostile_by_stance": false,
                "can_mark": null,
                "mark_blocked_text": null,
            })
        };
        let hers = row_of(&mut tw, ada)?;
        check_eq!(
            hers["parties"],
            json!([own("A"), other("B", Value::Null, false)])
        );
        // What a stance opened with is a mark that a clear returns to.
        let theirs = row_of(&mut tw, bo)?;
        check_eq!(
            theirs["parties"],
            json!([other("A", json!("hostile"), true), own("B")])
        );
        let pilots = row_of(&mut tw, cy)?;
        check_eq!(
            (&pilots["party"], &pilots["party_count"]),
            (&json!("A"), &json!(2))
        );
        check_eq!(pilots["parties"], Value::Null);
        for who in [dee, eve] {
            check_eq!(row_of(&mut tw, who)?, Value::Null);
        }

        // Ada marks B. The host keeps a copy of what it sends, and nobody but her reads it.
        let with = |mark| other("B", mark, false);
        for (mark, word) in [
            (Some(Mark::Hostile), json!("hostile")),
            (Some(Mark::Friendly), json!("friendly")),
            (None, Value::Null),
        ] {
            let before = everybody.map(|who| told(&tw, who));
            if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
                book.note_mark(&site, (a, b), mark);
            }
            with_ctx(&mut tw, |ctx| field_written(ctx, &site));
            check_eq!(
                row_of(&mut tw, ada)?["parties"],
                json!([own("A"), with(word)])
            );
            check_eq!(row_of(&mut tw, bo)?, theirs);
            check_eq!(row_of(&mut tw, cy)?, pilots);
            for who in [dee, eve] {
                check_eq!(row_of(&mut tw, who)?, Value::Null);
            }
            let now = everybody.map(|who| told(&tw, who));
            check_eq!(
                now,
                [before[0] + 1, before[1], before[2], before[3], before[4]]
            );
        }

        // A unit of B leaves the field: B's leader is told, and the other side is not.
        let before = everybody.map(|who| told(&tw, who));
        live.units.retain(|row| row.unit != ObjId(904));
        write(&mut tw, live.clone());
        let now = everybody.map(|who| told(&tw, who));
        check_eq!(
            now,
            [before[0], before[1] + 1, before[2], before[3], before[4]]
        );
        // Nor is anybody told that a record was written again with nothing new for them in it.
        live.at_ms += 5_000;
        write(&mut tw, live.clone());
        check_eq!(everybody.map(|who| told(&tw, who)), now);

        // A leader with a party in two fields marks in the first, so in the other the feed says where.
        let mut first = live.clone();
        first.field.site = CanonicalId::new("ahuna_port")?;
        write(&mut tw, first);
        let frame = pull(&mut tw, ada, json!({})).ok_or("the feed answers")?;
        let marks: Vec<&Value> = rows(&frame["active_fields"])?
            .iter()
            .map(|row| &row["parties"][1])
            .collect();
        check_eq!(marks[0]["can_mark"], json!(true));
        check_eq!(marks[1]["can_mark"], json!(false));
        let elsewhere = marks[1]["mark_blocked_text"].as_str().ok_or("a reason")?;
        check!(elsewhere.contains("Ahuna Flank"), "{elsewhere}");
        // Both are the first field of their site, so the command that names the other one says the same.
        let events = tw.run(ada, &format!("+field/mark {site}#1/B=hostile"));
        let said = tw.seen_by(&events, ada).join("\n");
        check!(said.contains(elsewhere), "{elsewhere}: {said}");

        // A leader who is held keeps what is theirs to know, and marks nobody.
        crew_at(&mut tw, ada, captured);
        let row = pull(&mut tw, ada, json!({})).ok_or("the feed answers")?;
        let row = &row["active_fields"]["rows"][0]["parties"][1];
        check_eq!(row["can_mark"], json!(false));
        let events = tw.run(ada, "+field/mark B=hostile");
        let said = tw.seen_by(&events, ada).join("\n");
        let blocked = row["mark_blocked_text"].as_str().ok_or("a reason")?;
        check!(said.contains(blocked), "{blocked}: {said}");
        Ok(())
    }

    /// **A void is offered to the one leader who may take it.** The one whose standing it was as well,
    /// the friend who was fired on and a stranger read nothing of it. To ask leaves it open, and the
    /// next command closes it.
    #[test]
    fn a_void_is_offered_to_the_one_who_may_take_it() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let [ada, org, friend, eve] =
            ["Ada", "Org", "Friend", "Eve"].map(|name| tw.spawn_player(name));
        let site = CanonicalId::new("ahuna_port")?;
        let now_ic = tw.world().world_ic_now().at;
        let faction = with_ctx(&mut tw, |ctx| {
            mush_faction::ensure_faction(ctx, "Skulk Syndicate")
        })?;
        let grant = |tw: &mut mush_testkit::TestWorld, ordinal: u32, until_ic: i64| {
            let opened_at = tw.world().now();
            for subject in [ada, org] {
                let prefix = crate::field::standing::cause_prefix(&site, ordinal);
                let cause = format!("{prefix}ab:{}:{}", subject.0, friend.0);
                with_ctx(tw, |ctx| {
                    mush_faction::record_voidable_standing(
                        ctx,
                        &cause,
                        subject,
                        &[mush_faction::StandingEffect { faction, delta: -4 }],
                        "Fire by party A on party B.",
                        Some(ada),
                        Some(mush_faction::VoidWindow {
                            opened_at,
                            until_ic,
                        }),
                    )
                })?;
            }
            with_ctx(tw, |ctx| void_changed(ctx.w, ada));
            Ok::<(), String>(())
        };
        let offer = |tw: &mut mush_testkit::TestWorld, who| {
            let args = json!({ "sections": ["active_fields"] });
            let frame = pull(tw, who, args).unwrap_or_default();
            frame["active_fields"]["void_offer"].clone()
        };
        check_eq!(offer(&mut tw, ada), Value::Null);
        grant(&mut tw, 3, now_ic + 600)?;
        let change = json!({
            "ordinal": 3,
            "party": "B",
            "effects": [{ "faction_name": "Skulk Syndicate", "delta": -4 }],
            "site": "ahuna_port",
            "port_name": "Ahuna Flank",
        });
        let open = json!({
            "change_count": 2,
            "changes": [change],
            "until_ic": now_ic + 600,
            "can_void": true,
            "void_blocked_text": null,
        });
        for _ in 0..10 {
            tw.set_now(tw.world().now() + 1);
            check_eq!(offer(&mut tw, ada), open);
        }
        for who in [org, friend, eve] {
            check_eq!(offer(&mut tw, who), Value::Null);
        }
        check_eq!(
            [ada, org, friend, eve].map(|who| told(&tw, who)),
            [1, 0, 0, 0]
        );
        // A faction that hides itself has no name here, as nowhere else.
        tw.exec_ok(mush_core::GOD, "@faction/set Skulk Syndicate=hidden:true");
        let effect = &offer(&mut tw, ada)["changes"][0]["effects"][0];
        check_eq!(*effect, json!({ "faction_name": null, "delta": -4 }));
        tw.exec_ok(mush_core::GOD, "@faction/set Skulk Syndicate=hidden:false");

        // The void is the first thing that she types.
        let run = |tw: &mut mush_testkit::TestWorld, line: &str| {
            let events = tw.run(ada, line);
            tw.seen_by(&events, ada).join("\n")
        };
        let said = run(&mut tw, "+field/void");
        check!(said.contains("2 standing change(s)"), "{said}");
        check_eq!(offer(&mut tw, ada), Value::Null);
        check_eq!(
            [ada, org, friend, eve].map(|who| told(&tw, who)),
            [2, 0, 0, 0]
        );

        // Of another one she first types something else, and that closes it.
        tw.set_now(tw.world().now() + 5);
        grant(&mut tw, 4, now_ic + 600)?;
        check!(offer(&mut tw, ada).is_object());
        tw.set_now(tw.world().now() + 5);
        let _ = run(&mut tw, "+field");
        check_eq!(offer(&mut tw, ada), Value::Null);
        let said = run(&mut tw, "+field/void");
        check!(
            said.contains(crate::field::standing::NOTHING_TO_VOID),
            "{said}"
        );

        // One that nobody can take any more is no offer either, and a captive is told why not.
        tw.set_now(tw.world().now() + 5);
        grant(&mut tw, 5, now_ic - 1)?;
        check_eq!(offer(&mut tw, ada), Value::Null);
        let now_ic = tw.world().world_ic_now().at;
        grant(&mut tw, 6, now_ic + 600)?;
        let ship = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", ObjId(1), None)?;
        crew_at(
            &mut tw,
            ada,
            crew::CrewLocation::Captured {
                carrier: ship,
                captor: friend,
                since_ic: 50,
            },
        );
        let held = offer(&mut tw, ada);
        check_eq!(held["can_void"], json!(false));
        let said = run(&mut tw, "+field/void");
        let blocked = held["void_blocked_text"].as_str().ok_or("a reason")?;
        check!(said.contains(blocked), "{blocked}: {said}");
        Ok(())
    }
}
