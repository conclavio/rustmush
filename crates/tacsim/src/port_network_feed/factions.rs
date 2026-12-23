//! The `factions` section of `port.network`.

use mush_core::{ObjId, World};
use mush_faction::{Faction, FactionState, public_standing};
use serde_json::{Value, json};
use smol_str::SmolStr;

use super::PortNetworkParams;
use crate::port_feed_wire::{capped, preview};

/// Maximum factions returned in one frame.
pub(super) const MAX_FACTIONS: usize = 64;

fn build_faction_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    f: &Faction,
) -> Value {
    let standing = public_standing(w, f.id, actor).map(|sv| {
        json!({
            "score": sv.score,
            "band": sv.band,
        })
    });
    let edges: Vec<Value> = f
        .edges
        .iter()
        .filter(|e| {
            state.visibility_passes(actor, is_staff, f.id, e.visibility)
                && state
                    .factions
                    .get(&e.to)
                    .is_some_and(|target| state.faction_listed(actor, is_staff, target))
        })
        .map(|e| {
            let target_name = state
                .factions
                .get(&e.to)
                .map(|t| t.name.as_str())
                .unwrap_or("unknown");
            json!({
                "kind": e.kind.label(),
                "to_faction_id": is_staff.then_some(e.to.0),
                "to_faction_name": target_name,
                "visibility": is_staff.then(|| e.visibility.label()),
            })
        })
        .collect();

    let (charter, charter_truncated) = preview(&f.charter);
    json!({
        "id": is_staff.then_some(f.id.0),
        "name": f.name.as_str(),
        "aliases": f.aliases.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "charter": charter,
        "charter_truncated": charter_truncated,
        // `+faction` never says that a faction has a backer (B-524).
        "organization_id": f.org.filter(|_| is_staff).map(|o| o.0),
        "is_member": state.is_member(actor, f.id),
        "standing": standing,
        "edges": edges,
    })
}

/// The listed factions: the reader's own first, then by name, as a player has no number to read them
/// by.
pub(super) fn build_factions_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    params: &PortNetworkParams,
) -> Value {
    let named = params.faction.as_deref();
    let wanted = named.map(|name| state.faction_by_name(name).map(|f| f.id));
    let mut seen: Vec<&Faction> = state
        .factions
        .values()
        .filter(|f| params.faction_id.is_none_or(|id| f.id.0 == id))
        .filter(|f| wanted.is_none_or(|id| id == Some(f.id)))
        .filter(|f| state.faction_listed(actor, is_staff, f))
        .collect();
    seen.sort_by_key(|f| (!state.is_member(actor, f.id), f.name.to_ascii_lowercase()));
    capped(seen, MAX_FACTIONS, |f| {
        build_faction_json(w, state, actor, is_staff, f)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_faction::{FactionId, FactionMembership, Visibility};

    use crate::port_feed_wire::MAX_FEED_FRAME_BYTES;
    use crate::port_feed_wire::test_rig::{name_faults, pull, rows as rows_of};
    use crate::port_network_feed::PORT_NETWORK_FEED;
    use crate::port_network_feed::tests::{TestResult, enabled_world};

    /// **B-554, B-553**: charters at full length used to refuse the whole frame. Each is a preview now.
    /// When the rows are still too many bytes the last factions go, the frame says so, and the other
    /// sections stay. The reader's own faction is first and the rest go by name.
    #[test]
    fn long_faction_records_do_not_cost_the_reader_the_frame() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "\u{2014}".repeat(5_000);
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for id in 1..=40 {
            let mut row = Faction::new(FactionId(id), &format!("House {:02}", 41 - id));
            row.charter = long.clone();
            state.factions.insert(FactionId(id), row);
        }
        state.members.insert(
            (alice, FactionId(3)),
            FactionMembership {
                character: alice,
                faction: FactionId(3),
                title: SmolStr::new("Agent"),
                level: 2,
                visibility: Visibility::Public,
                since: 100,
            },
        );
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows_of(&frame["factions"])?;
        check_eq!(list.len(), 40);
        let names: Vec<&Value> = list.iter().take(3).map(|row| &row["name"]).collect();
        check_eq!(
            names,
            [&json!("House 38"), &json!("House 01"), &json!("House 02")]
        );
        check_eq!(list[0]["charter_truncated"], json!(true));
        check!(
            list[0]["charter"].as_str().is_some_and(|c| c.len() <= 512),
            "{}",
            list[0]
        );

        // Aliases are sent whole, so a great many of them still pass the limit.
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for row in state.factions.values_mut() {
            row.aliases = (0..200)
                .map(|n| SmolStr::new(format!("alias number {n}")))
                .collect();
        }
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check!(serde_json::to_vec(&frame)?.len() <= MAX_FEED_FRAME_BYTES);
        let kept = rows_of(&frame["factions"])?;
        check!((1..40).contains(&kept.len()), "{} kept", kept.len());
        check_eq!(kept[0]["name"], json!("House 38"));
        check_eq!(frame["factions"]["total"], json!(40));
        check_eq!(frame["factions"]["truncated"], json!(true));
        check_eq!(rows_of(&frame["my_memberships"])?.len(), 1);
        Ok(())
    }
}
