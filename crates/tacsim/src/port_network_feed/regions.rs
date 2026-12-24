//! The `regions` section of `port.network`: who holds which territory.

use mush_core::{ObjId, World};
use mush_faction::{ControlRecord, FactionState, Region, region_footprint};
use serde_json::{Value, json};

use crate::port_feed_wire::capped;

/// Maximum territory regions returned in one frame.
pub(super) const MAX_REGIONS: usize = 64;

fn build_control_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    rec: &ControlRecord,
) -> Option<Value> {
    if !state.control_visible(actor, is_staff, rec) {
        return None;
    }
    let holder = state.factions.get(&rec.faction)?;
    let contested_by: Vec<Value> = rec
        .contested_by
        .iter()
        .filter_map(|fid| {
            let cf = state.factions.get(fid)?;
            state.faction_listed(actor, is_staff, cf).then(|| {
                json!({
                    "faction_id": is_staff.then_some(cf.id.0),
                    "faction_name": cf.name.as_str(),
                })
            })
        })
        .collect();
    Some(json!({
        "faction_id": is_staff.then_some(holder.id.0),
        "faction_name": holder.name.as_str(),
        "kind": rec.kind.label(),
        // `+territory` prints the holder, the kind, the date and the contests.
        "strength": is_staff.then_some(rec.strength),
        "visibility": is_staff.then(|| rec.visibility.label()),
        "since_ic": is_staff.then_some(rec.since_ic),
        "since_date_text": rec.since_date(),
        "contested_by": contested_by,
    }))
}

fn build_region_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    region: &Region,
) -> Value {
    let control: Vec<Value> = state
        .control
        .get(&region.id)
        .into_iter()
        .flatten()
        .filter_map(|rec| build_control_json(state, actor, is_staff, rec))
        .collect();
    let footprint = region_footprint(w, region).map(|at| {
        json!({
            "kind": at.kind,
            "name": at.name,
            "width_m": at.width_m,
            "height_m": at.height_m,
            "x_m": at.x_m,
            "y_m": at.y_m,
        })
    });
    json!({
        "id": region.id.0,
        "name": region.name.as_str(),
        "atlas": region.atlas.as_deref(),
        "footprint": footprint,
        "control": control,
    })
}

/// The regions: those a faction of the reader is seen to hold first, then by name. The order asks what
/// the row shows, so that it does not tell a member of a covert hold.
pub(super) fn build_regions_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    region_id: Option<u64>,
) -> Value {
    let own = |region: &Region| {
        state
            .control
            .get(&region.id)
            .into_iter()
            .flatten()
            .any(|rec| {
                state.is_member(actor, rec.faction) && state.control_visible(actor, is_staff, rec)
            })
    };
    let mut seen: Vec<&Region> = state
        .regions
        .values()
        .filter(|r| region_id.is_none_or(|wanted| r.id.0 == wanted))
        .collect();
    seen.sort_by_cached_key(|r| (!own(r), r.name.to_ascii_lowercase()));
    capped(seen, MAX_REGIONS, |r| {
        build_region_json(w, state, actor, is_staff, r)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_faction::{ControlKind, Faction, FactionId, FactionMembership, RegionId, Visibility};
    use smol_str::SmolStr;

    use crate::port_feed_wire::test_rig::pull;
    use crate::port_network_feed::PORT_NETWORK_FEED;
    use crate::port_network_feed::tests::{TestResult, enabled_world};

    /// **B-519**: an officer reads their faction's covert hold where `+territory` prints it. A member
    /// below that rank and an outsider read the frame they would read if there were none.
    #[test]
    fn a_covert_hold_is_its_officers_to_read_and_changes_nothing_for_others() -> TestResult {
        let mut tw = enabled_world();
        let officer = tw.spawn_player("Officer");
        let member = tw.spawn_player("Member");
        let outsider = tw.spawn_player("Outsider");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        let guild = FactionId(1);
        state
            .factions
            .insert(guild, Faction::new(guild, "Freeport Guild"));
        for (who, level) in [(officer, 2), (member, 1)] {
            state.members.insert(
                (who, guild),
                FactionMembership {
                    character: who,
                    faction: guild,
                    title: SmolStr::new("Agent"),
                    level,
                    visibility: Visibility::Public,
                    since: 100,
                },
            );
        }
        for (id, name) in [(10, "Aft Docks"), (11, "Bore Four")] {
            state.regions.insert(
                RegionId(id),
                Region {
                    id: RegionId(id),
                    name: SmolStr::new(name),
                    note: String::new(),
                    zones: Vec::new(),
                    atlas: None,
                },
            );
        }
        let readers = [officer, member, outsider];
        let read = |tw: &mut mush_testkit::TestWorld| {
            readers.map(|who| {
                let events = tw.run(who, "+territory");
                let said = tw.seen_by(&events, who).join("\n");
                (pull(tw, who, PORT_NETWORK_FEED, json!({})), said)
            })
        };
        let before = read(&mut tw);
        tw.world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?
            .control
            .insert(
                RegionId(11),
                vec![ControlRecord {
                    region: RegionId(11),
                    faction: guild,
                    kind: ControlKind::Covert,
                    strength: 3,
                    contested_by: Vec::new(),
                    visibility: Visibility::Covert,
                    since_ic: 1_200,
                }],
            );
        let [hers, rest @ ..] = read(&mut tw);
        check_eq!(rest.as_slice(), before.get(1..).unwrap_or_default());
        check!(hers.1.contains("Freeport Guild (covert"), "{}", hers.1);
        let frame = hers.0.ok_or("the feed answers")?;
        // Held by her own faction, so it leads the list for her alone.
        let first = &frame["regions"]["rows"][0];
        check_eq!(first["name"], json!("Bore Four"));
        check_eq!(first["control"][0]["faction_name"], json!("Freeport Guild"));
        check_eq!(first["control"][0]["kind"], json!("covert"));
        // What `+territory` leaves out stays out for her too.
        for withheld in ["strength", "visibility", "since_ic"] {
            check!(first["control"][0][withheld].is_null(), "{first}");
        }
        Ok(())
    }
}
