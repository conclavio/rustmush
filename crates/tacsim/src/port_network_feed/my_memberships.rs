//! The `my_memberships` section of `port.network`.

use mush_core::ObjId;
use mush_faction::{FactionMembership, FactionState, Visibility};
use serde_json::{Value, json};

use crate::port_feed_wire::{NO_CAP, capped};

fn build_membership_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    m: &FactionMembership,
) -> Value {
    let faction_name = state
        .factions
        .get(&m.faction)
        .map_or("unknown", |f| f.name.as_str());
    json!({
        "faction_id": is_staff.then_some(m.faction.0),
        "faction_name": faction_name,
        "title": m.title.as_str(),
        "level": m.level,
        // `+faction` tells a member that they are covert and nothing of the other
        // labels, and it never prints when they joined.
        "visibility": (is_staff || m.visibility == Visibility::Covert)
            .then(|| m.visibility.label()),
        "since_utc": is_staff.then_some(m.since),
        "is_officer": state.is_officer(actor, m.faction),
        "can_read_intel": state.can_read_intel(actor, m.faction),
    })
}

/// The `my_memberships` section.
pub(super) fn build_memberships_section(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
) -> Value {
    capped(state.memberships_of(actor).collect(), NO_CAP, |m| {
        build_membership_json(state, actor, is_staff, m)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_faction::{Faction, FactionId};
    use smol_str::SmolStr;

    use crate::port_network_feed::tests::{TestResult, enabled_world, every};
    use crate::port_network_feed::{PortNetworkParams, build_port_network_frame};

    /// `+faction` tells a member their level, their title and whether they are
    /// covert. It does not say which other label staff put on the record, nor when
    /// it was made, and no command gives a player the number of a faction.
    #[test]
    fn a_member_reads_of_their_membership_what_the_faction_command_prints() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        for (visibility, told) in [
            (Visibility::Public, Value::Null),
            (Visibility::MembersKnow, Value::Null),
            (Visibility::OfficersKnow, Value::Null),
            (Visibility::Covert, json!("covert")),
        ] {
            let state = tw
                .world_mut()
                .module_state_mut::<FactionState>()
                .ok_or("factions are composed")?;
            for (id, name) in [(1, "Freeport Guild"), (2, "Dock Union")] {
                state
                    .factions
                    .insert(FactionId(id), Faction::new(FactionId(id), name));
            }
            for who in [alice, ObjId(1)] {
                state.members.insert(
                    (who, FactionId(1)),
                    FactionMembership {
                        character: who,
                        faction: FactionId(1),
                        title: SmolStr::new("Agent"),
                        level: 2,
                        visibility,
                        since: 100,
                    },
                );
            }
            let named = PortNetworkParams {
                faction: Some("freeport guild".to_owned()),
                ..every()
            };
            let w = &tw.engine().world;
            let frame = build_port_network_frame(None, w, alice, &named);
            check_eq!(frame["factions"]["rows"].as_array().map(Vec::len), Some(1));
            check_eq!(
                frame["factions"]["rows"][0]["name"],
                json!("Freeport Guild")
            );
            let mine = &frame["my_memberships"]["rows"][0];
            check_eq!(mine["faction_name"], json!("Freeport Guild"));
            check_eq!(mine["level"], json!(2));
            check_eq!(mine["visibility"], told, "{visibility:?}");
            check!(mine["since_utc"].is_null(), "{mine}");
            check!(mine["faction_id"].is_null(), "{mine}");

            let frame = build_port_network_frame(None, w, ObjId(1), &named);
            let staff = &frame["my_memberships"]["rows"][0];
            check_eq!(staff["visibility"], json!(visibility.label()));
            check_eq!(staff["since_utc"], json!(100));
            check_eq!(staff["faction_id"], json!(1));
        }
        Ok(())
    }
}
