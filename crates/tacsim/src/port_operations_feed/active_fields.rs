//! The `active_fields` section of `port.operations`: the fields the reader has a part in.

use mush_core::{HookReadContext, ObjId, World};
use serde_json::{Value, json};

use crate::field::{FieldBook, FieldLive, FieldUnit, crew, parties};
use crate::port::coop::name_of;
use crate::port::ship::is_crew_of;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, site_fields};

/// Whether `actor` is crew aboard the carrier of `row` now. The row's list is everyone who was aboard
/// at admission and is never rewritten, so alone it would also pass a captive, a passenger, and
/// someone who has since left her (B-545).
fn crew_aboard(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    live: &FieldLive,
    row: &FieldUnit,
    actor: ObjId,
) -> bool {
    row.aboard.contains(&actor)
        && crew::held(w, actor).is_none()
        && crew::inside(w, actor, row.unit)
        && (is_crew_of(w, actor, row.unit)
            || ctx.is_some_and(|hook| {
                live.parties
                    .iter()
                    .find(|party| party.party == row.party)
                    .is_some_and(|party| parties::on_roster(hook, party, actor))
            }))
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
        // `+field`'s own order: the party the actor leads now, by the operation's current roster
        // and not by the leader named at admission, then the unit they pilot. Crew aboard a
        // carrier come last; `+field` has no such case.
        let actor_party = ctx
            .and_then(|hook| parties::led_now(hook, live, actor))
            .or_else(|| {
                live.units
                    .iter()
                    .find(|u| u.pilot.as_ref().is_some_and(|(who, _)| *who == actor))
                    .or_else(|| {
                        live.units
                            .iter()
                            .find(|u| crew_aboard(ctx, w, live, u, actor))
                    })
                    .map(|u| u.party)
            });
        let Some(party_id) = actor_party else {
            continue;
        };
        let actor_units: Vec<Value> = live
            .units
            .iter()
            .filter(|u| u.party == party_id)
            .map(|u| {
                json!({
                    "unit_id": u.unit.to_string(),
                    "unit_name": name_of(w, u.unit),
                    "is_pilot": u.pilot.as_ref().is_some_and(|(who, _)| *who == actor),
                    "is_aboard": u.aboard.contains(&actor),
                    "arrived": u.arrived,
                })
            })
            .collect();
        let row = json!({
            "ordinal": live.field.ordinal,
            "opened_ic": live.opened_ic,
            "at_field_ms": live.at_ms,
            "party": party_id.letter().to_string(),
            "party_count": live.parties.len(),
            "party_units": actor_units,
        });
        out.push(merged(row, site_fields(w, Some(site))));
    }
    marked(capped(out, NO_CAP, |row| row), unreadable)
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use std::collections::BTreeSet;

    use mush_core::{CanonicalId, ObjKind};
    use smol_str::SmolStr;

    use crate::detachment::sortie::{OperationId, SortieHandles};
    use crate::field::{FieldParty, PartyKey};
    use crate::port_feed_wire::test_rig::{commit, name_faults, rows, wired_world};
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
                json!({ "rows": [], "total": null, "truncated": false, "record_unreadable": true })
            );
        }
        Ok(())
    }
}
