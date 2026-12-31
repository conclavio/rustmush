//! The `salvage` section of `port.operations`: what the reader surveyed, and the salvaged hulls
//! they have a part in.

use std::cmp::Reverse;

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use serde_json::{Value, json};

use super::{SiteRecords, gate_json};
use crate::port::coop::name_of;
use crate::port::families::PortHandles;
use crate::port_feed_wire::{capped, marked, merged, site_fields};
use crate::store::TacsimStore;
use crate::surface::claim::{
    ClaimRole, claim_roles, custody_records, effective_window, may_contest, may_file,
};
use crate::surface::salvage::{ClaimSeam, SalvageCustody};
use crate::surface::site_record::SiteRecord;

/// Maximum salvage custody records returned per frame.
const MAX_CUSTODY_ROWS: usize = 32;

fn claim_role_label(role: ClaimRole) -> &'static str {
    match role {
        ClaimRole::Custodian => "custodian",
        ClaimRole::Title => "title",
        ClaimRole::Landholder => "landholder",
        ClaimRole::Evidence => "evidence",
    }
}

/// Strictly the reader's own surveyed salvage memories (Q-CF-28); never expose raw `rec.units`,
/// `rec.objects`, or another principal's `rec.known` rows.
fn build_known_salvage_json(
    w: &World,
    actor: ObjId,
    site: &CanonicalId,
    rec: &SiteRecord,
) -> Option<Value> {
    let known = rec.known.iter().find(|k| k.principal == actor)?;
    if known.items.is_empty() {
        return None;
    }
    let items: Vec<Value> = known
        .items
        .iter()
        .map(|item| {
            json!({
                "kind": item.0.word(),
                "cell_x": item.1,
                "cell_y": item.2,
            })
        })
        .collect();
    let row = json!({ "seen_ic": known.seen_ic, "items": items });
    Some(merged(row, site_fields(w, Some(site))))
}

/// **What the reader is told of a hull in custody**, `None` for a stranger to her claim, who does not
/// learn that there is one.
pub(super) fn told(
    w: &World,
    site: Option<&CanonicalId>,
    row: &SalvageCustody,
    actor: ObjId,
) -> Option<Value> {
    Some(build_custody_json(w, site, row, &claim_roles(row, actor)?))
}

/// **What the reader may do about the claim on her**: the custodian files it, and anybody else with a
/// part in it contests it.
fn build_acts_json(
    ctx: Option<&HookReadContext<'_>>,
    actor: ObjId,
    site: Option<&CanonicalId>,
    row: &SalvageCustody,
) -> Value {
    let (file, contest) = match ctx {
        Some(ctx) if row.holder == actor => (Some(may_file(ctx, actor, site, row)), None),
        Some(ctx) => (None, Some(may_contest(ctx, actor, site, row))),
        None => (None, None),
    };
    merged(gate_json("file", file), gate_json("contest", contest))
}

/// A salvaged hull the reader has a part in. `site` is where she was brought to, or none while she is
/// in space. `+salvage` prints neither the ids nor the recovery, so only her custodian reads them.
fn build_custody_json(
    w: &World,
    site: Option<&CanonicalId>,
    c: &SalvageCustody,
    roles: &[ClaimRole],
) -> Value {
    let (claim_status, claim_contract_id) = match c.claim {
        ClaimSeam::Owed => ("owed", None),
        ClaimSeam::Filed { contract } => ("filed", Some(contract)),
    };
    // The end is on the real clock. While an outage pauses it nobody knows when it will be.
    let window = effective_window(w, c);
    let paused = window.is_some_and(|(_, paused)| paused);
    let contests = c.file.as_deref().map_or(0, |file| file.contests.len());
    let filed = claim_contract_id.is_some();
    let holds = roles.contains(&ClaimRole::Custodian);
    let row = json!({
        "roles": roles.iter().copied().map(claim_role_label).collect::<Vec<_>>(),
        "hull_id": c.hull.to_string(),
        "hull_name": name_of(w, c.hull),
        "in_space": site.is_none(),
        "carrier_id": holds.then(|| c.carrier.to_string()),
        "carrier_name": name_of(w, c.carrier),
        "recovered_by_id": holds.then(|| c.recovered_by.to_string()),
        "recovered_ic": holds.then_some(c.recovered_ic),
        "left_ic": c.left_ic.filter(|_| holds),
        "claim_status": claim_status,
        "claim_contract_id": claim_contract_id,
        "claim_window_ends_utc": window.filter(|_| !paused).map(|(end, _)| end),
        "claim_window_paused": filed.then_some(paused),
        "claim_contest_count": filed.then_some(contests),
    });
    merged(row, site_fields(w, site))
}

/// The salvaged hulls the reader has a part in, as `+salvage` lists them. Those they hold come first,
/// the last recovered at the top. The rest go by number: an order by time would tell the reader when
/// each was recovered, which the row withholds.
fn build_custody_list(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    site_filter: Option<&str>,
) -> Value {
    let reads = ctx.zip(w.module_state::<PortHandles>());
    let records = custody_records(w, |key| {
        let (hook, handles) = reads?;
        hook.action_state(&handles.families.sites, key)
            .ok()
            .flatten()
    });
    let mut seen: Vec<(Option<CanonicalId>, &SalvageCustody, Value)> = records
        .into_iter()
        .filter(|(site, _)| {
            site_filter.is_none_or(|wanted| {
                site.as_ref()
                    .is_some_and(|site| site.as_str().eq_ignore_ascii_case(wanted))
            })
        })
        .filter_map(|(site, row)| {
            let told = told(w, site.as_ref(), row, actor)?;
            Some((site, row, told))
        })
        .collect();
    seen.sort_by_key(|(_, row, _)| {
        let held = row.holder == actor;
        (!held, Reverse(held.then_some(row.recovered_ic)), row.hull)
    });
    capped(seen, MAX_CUSTODY_ROWS, |(site, row, told)| {
        merged(told, build_acts_json(ctx, actor, site.as_ref(), row))
    })
}

/// What the sites' records hold for the reader. The hulls under tow in space are in the space state,
/// so `custody` is marked too while that is held for repair.
pub(super) fn build_salvage_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    records: &SiteRecords<'_>,
    site_filter: Option<&str>,
) -> Value {
    let custody = build_custody_list(ctx, w, actor, site_filter);
    let custody_unreadable = records.unreadable || store.is_space_state_held();
    json!({
        "known_salvage": records.list(|site, rec| build_known_salvage_json(w, actor, site, rec)),
        "custody": marked(custody, custody_unreadable),
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::ObjKind;

    use crate::port_feed_wire::test_rig::{
        commit, foreign_handles, handles_mut, name_faults, rows, stage_lane, wired_world,
    };
    use crate::port_operations_feed::open_fields::build_open_field_json;
    use crate::port_operations_feed::tests::{TestResult, pull};
    use crate::surface::site_record::{
        GroundKind, GroundObject, KnownItem, KnownSalvage, KnownWhat, LeftCondition, LeftUnit,
        PromotedBy, Promotion, SITE_RECORD_SCHEMA, SiteKey, SitePose,
    };

    /// **A custodian who is held can file nothing**, and the feed says so in the words of the command
    /// (Q-42-2), before it says anything about the claim.
    #[test]
    fn a_held_custodian_is_told_that_they_are_held() -> TestResult {
        use crate::field::crew::{CREW_FORMAT, CrewCondition, CrewLocation, CrewRecord};
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", bob, None)?;
        let site = CanonicalId::new("occator_port")?;
        let mut rec = SiteRecord::new(site.clone());
        rec.custody.push(SalvageCustody {
            hull: carrier,
            holder: alice,
            carrier,
            recovered_by: alice,
            recovered_ic: 1_100,
            left_ic: None,
            claim: ClaimSeam::Owed,
            operation: None,
            pin: None,
            file: None,
            told: Vec::new(),
            evidence: Vec::new(),
            at_risk: Vec::new(),
        });
        let sites = handles_mut(&mut tw)?.families.sites.clone();
        commit(&mut tw, &sites, &SiteKey(site), rec)?;
        let mut answers = Vec::new();
        for held in [false, true] {
            if held {
                crate::field::crew::hold_for_tests(
                    tw.world_mut(),
                    CrewRecord {
                        format: CREW_FORMAT,
                        character: alice,
                        location: CrewLocation::Captured {
                            carrier,
                            captor: bob,
                            since_ic: 50,
                        },
                        condition: CrewCondition::Fit,
                        at_ic: 50,
                        organizer: None,
                        extraction: None,
                        treatment: None,
                        resolve_permille: None,
                    },
                );
            }
            let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
            let row = &frame["salvage"]["custody"]["rows"][0];
            check_eq!(row["can_file"], json!(false));
            let blocked = row["file_blocked_text"].as_str().ok_or("a reason")?;
            let events = tw.run(alice, &format!("+salvage/claim {carrier} go"));
            let said = tw.seen_by(&events, alice).join("\n");
            check!(said.contains(blocked), "{blocked}: {said}");
            answers.push(blocked.to_owned());
        }
        check!(answers[0] != answers[1], "{answers:?}");
        Ok(())
    }

    /// **B-552**: a site record that does not read marks the three lists made from it, whichever
    /// section they are in.
    #[test]
    fn salvage_of_a_site_that_does_not_read_says_so() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        for (dark, total) in [(false, json!(0)), (true, Value::Null)] {
            if dark {
                handles_mut(&mut tw)?.families.sites = foreign_handles()?.families.sites;
            }
            let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            for (name, list) in [
                ("known_salvage", &salvage["known_salvage"]),
                ("custody", &salvage["custody"]),
                ("open_fields", &frame["open_fields"]),
            ] {
                check_eq!((name, rows(list)?.len()), (name, 0));
                check_eq!((name, &list["record_unreadable"]), (name, &json!(dark)));
                check_eq!((name, &list["total"]), (name, &total));
            }
        }
        Ok(())
    }

    /// The hulls under tow in space are in the space state. When a document of it does not read, all
    /// of it is held for repair and no such row is found, so `custody` says that rows may be missing.
    #[test]
    fn a_space_state_held_for_repair_marks_the_custody_list_alone() -> TestResult {
        use crate::space::{load_space_kv_entry, space_custody_key};
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        for (held, total) in [(false, json!(0)), (true, Value::Null)] {
            if held {
                let store = tw.world_mut().module_state_mut::<TacsimStore>();
                let key = space_custody_key(mush_sim::DomainId(1));
                load_space_kv_entry(store.ok_or("the store")?, &key, &json!({ "format": 999 }));
            }
            let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            check_eq!(salvage["custody"]["record_unreadable"], json!(held));
            check_eq!(salvage["custody"]["total"], total);
            for list in [&salvage["known_salvage"], &frame["open_fields"]] {
                check_eq!(list["record_unreadable"], json!(false));
            }
        }
        Ok(())
    }

    #[test]
    fn site_record_projection_hides_staff_truth_and_isolates_salvage() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", alice, None)?;
        let wreck = tw.world_mut().create(ObjKind::Thing, "Wreck", bob, None)?;
        let site_id = CanonicalId::new("occator_port")?;

        let rec = SiteRecord {
            schema: SITE_RECORD_SCHEMA,
            site: site_id.clone(),
            ordinal: 2,
            promoted: Some(Promotion {
                ordinal: 2,
                at_ic: 1_234,
                by: PromotedBy::Fire {
                    pilot: bob,
                    shooter: wreck,
                    target: carrier,
                },
                settled: Vec::new(),
                exits: Vec::new(),
            }),
            demoted_ic: None,
            units: vec![LeftUnit {
                unit: wreck,
                pose: SitePose::at_cell(10, 20),
                condition: LeftCondition::Wreck,
                epoch: None,
                left_ic: 900,
            }],
            objects: vec![GroundObject {
                id: 1,
                pose: SitePose::at_cell(12, 22),
                footprint: 1,
                kind: GroundKind::Remains {
                    of: Some(wreck),
                    mass_kg: 5_000,
                    merged: 1,
                },
                left_ic: 900,
            }],
            next_object: 1,
            known: vec![KnownSalvage {
                principal: alice,
                seen_ic: 1_000,
                items: vec![KnownItem(KnownWhat::Wreck, 10, 20)],
            }],
            side: 256,
            tows: crate::surface::tow::Tows::default(),
            custody: vec![SalvageCustody {
                hull: wreck,
                holder: alice,
                carrier,
                recovered_by: alice,
                recovered_ic: 1_100,
                left_ic: Some(900),
                claim: ClaimSeam::Owed,
                operation: None,
                pin: None,
                file: None,
                told: Vec::new(),
                evidence: Vec::new(),
                at_risk: Vec::new(),
            }],
            unlawful: Vec::new(),
            proven_unlawful: Vec::new(),
            land_grants: Vec::new(),
            consent_asks: Vec::new(),
            pending: Vec::new(),
            matter: crate::surface::site_record::SiteMatter::default(),
        };

        let w = &tw.engine().world;
        let known = build_known_salvage_json(w, alice, &site_id, &rec).ok_or("her salvage")?;
        let open = build_open_field_json(w, &site_id, &rec).ok_or("the field")?;
        // Must NEVER include `promoted.by` (who fired or marked is private).
        check!(open.get("by").is_none());
        check_eq!(name_faults(&json!([known, open])), Vec::<String>::new());

        // Bob must not see Alice's surveyed salvage, and NEVER the raw un-surveyed units/objects.
        check!(build_known_salvage_json(w, bob, &site_id, &rec).is_none());

        // The same through the engine, with more taken than one frame carries: a full record at
        // each of two sites. Bob's one is in no count of hers.
        let hers = rec.custody.first().cloned().ok_or("her custody")?;
        let sites = handles_mut(&mut tw)?.families.sites.clone();
        for (at, site) in [site_id, CanonicalId::new("ahuna_port")?]
            .into_iter()
            .enumerate()
        {
            let custody = (0..32_u32)
                .map(|n| {
                    let holder = if at == 1 && n == 31 { bob } else { alice };
                    SalvageCustody {
                        hull: ObjId(5_000 + n),
                        holder,
                        recovered_by: holder,
                        recovered_ic: 1_100 + i64::from(n),
                        ..hers.clone()
                    }
                })
                .collect();
            let full = SiteRecord {
                site: site.clone(),
                custody,
                ..rec.clone()
            };
            commit(&mut tw, &sites, &SiteKey(site), full)?;
        }
        for (reader, known, sent, total) in [(alice, 2, MAX_CUSTODY_ROWS, 63), (bob, 0, 1, 1)] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            check_eq!(rows(&salvage["known_salvage"])?.len(), known);
            check_eq!(rows(&frame["open_fields"])?.len(), 2);
            check_eq!(rows(&salvage["custody"])?.len(), sent);
            check_eq!(salvage["custody"]["total"], json!(total));
            check_eq!(salvage["custody"]["truncated"], json!(total > sent));
            check_eq!(name_faults(&frame), Vec::<String>::new());
            let last = &salvage["custody"]["rows"][0];
            check_eq!(last["roles"], json!(["custodian"]));
            check_eq!(last["recovered_ic"], json!(1_131));
            check_eq!(last["in_space"], json!(false));
            // Nothing is filed, so there is no window to say anything of.
            for of_claim in [
                "contract_id",
                "window_ends_utc",
                "window_paused",
                "contest_count",
            ] {
                check_eq!(last[format!("claim_{of_claim}")], Value::Null);
            }
        }
        // The `site` parameter asks of the salvage and of the open fields too.
        let args = json!({ "site": "ahuna_port" });
        let one = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        check_eq!(one["salvage"]["custody"]["total"], json!(31));
        check_eq!(one["open_fields"]["total"], json!(1));
        Ok(())
    }
}
