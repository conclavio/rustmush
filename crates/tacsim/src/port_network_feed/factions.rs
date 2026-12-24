//! The `factions` section of `port.network`.

use mush_core::{ObjId, World};
use mush_faction::{
    Faction, FactionState, MAX_STANDING_HISTORY, dossier, public_standing, standing_history,
};
use serde_json::{Value, json};
use smol_str::SmolStr;

use super::PortNetworkParams;
use crate::port_feed_wire::{NO_CAP, capped, preview};

/// Maximum factions returned in one frame.
pub(super) const MAX_FACTIONS: usize = 64;

/// One faction. The receipts of the reader's standing, the people and the pools come only with the one
/// that the client `named`.
fn build_faction_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    f: &Faction,
    named: bool,
) -> Value {
    let standing = public_standing(w, f.id, actor).map(|sv| {
        let receipts = named.then(|| {
            capped(
                standing_history(w, f.id, actor),
                MAX_STANDING_HISTORY,
                |change| {
                    json!({
                        "delta": change.delta,
                        "reason": change.reason,
                        "cause": change.cause,
                        "is_voided": change.is_voided,
                    })
                },
            )
        });
        json!({ "score": sv.score, "band": sv.band, "receipts": receipts })
    });
    let told = named.then(|| dossier(w, state, actor, is_staff, f));
    let resources = told.as_ref().and_then(|told| told.resources).map(|pools| {
        let pool = |(kind, amount)| json!({ "kind": kind, "amount": amount });
        pools.iter().map(pool).collect::<Vec<Value>>()
    });
    let (members, voices) = told.map_or((None, None), |told| {
        let members = capped(
            told.members,
            NO_CAP,
            |m| json!({ "name": m.name, "title": m.title, "level": m.level }),
        );
        (Some(members), told.voices)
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
        // `+factions` marks a hidden one for staff (B-551). A member is not told that theirs is.
        "is_hidden": is_staff.then_some(f.hidden),
        // `+faction` never says that a faction has a backer (B-524).
        "organization_id": f.org.filter(|_| is_staff).map(|o| o.0),
        "is_member": state.is_member(actor, f.id),
        "standing": standing,
        "members": members,
        "voices": voices,
        "resources": resources,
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
    let is_named = named.is_some() || params.faction_id.is_some();
    let mut seen: Vec<&Faction> = state
        .factions
        .values()
        .filter(|f| params.faction_id.is_none_or(|id| f.id.0 == id))
        .filter(|f| wanted.is_none_or(|id| id == Some(f.id)))
        .filter(|f| state.faction_listed(actor, is_staff, f))
        .collect();
    seen.sort_by_key(|f| (!state.is_member(actor, f.id), f.name.to_ascii_lowercase()));
    capped(seen, MAX_FACTIONS, |f| {
        build_faction_json(w, state, actor, is_staff, f, is_named)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{ObjKind, Powers};
    use mush_faction::{FactionId, FactionMembership, StandingEffect, Visibility};

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows as rows_of, with_ctx};
    use crate::port_network_feed::PORT_NETWORK_FEED;
    use crate::port_network_feed::tests::{TestResult, enabled_world};
    use mush_core::panel_wire::MAX_FEED_FRAME_BYTES;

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

    const GUILD: &str = "Freeport Guild";

    /// The Guild's row as `who` reads it when they name it, or null when there is none for them.
    fn dossier_of(tw: &mut mush_testkit::TestWorld, who: ObjId) -> Result<Value, String> {
        let args = json!({ "sections": ["factions"], "faction": GUILD });
        let frame = pull(tw, who, PORT_NETWORK_FEED, args).ok_or("the feed answers")?;
        let faults = name_faults(&frame);
        if !faults.is_empty() {
            return Err(format!("{faults:?}"));
        }
        Ok(rows_of(&frame["factions"])?
            .first()
            .cloned()
            .unwrap_or_default())
    }

    /// The lines of `command` about members, voices and pools, or about receipts.
    fn printed(tw: &mut mush_testkit::TestWorld, who: ObjId, command: &str) -> Vec<String> {
        let events = tw.run(who, &format!("{command} {GUILD}"));
        let lines = tw.seen_by(&events, who).into_iter();
        let told = |line: &String| {
            ["  Known members", "    ", "  Voice of", "  Resource:"]
                .iter()
                .any(|start| line.starts_with(start))
                || line.starts_with("  +")
                || line.starts_with("  -")
        };
        lines.filter(told).collect()
    }

    /// What `+faction` would print of the row.
    fn as_printed(row: &Value) -> Result<Vec<String>, String> {
        let word = |v: &Value| v.as_str().map(str::to_owned).ok_or(format!("a word: {v}"));
        let members = rows_of(&row["members"])?;
        let mut lines = vec![format!("  Known members ({}):", members.len())];
        for m in members {
            let mut line = format!("    {}", word(&m["name"])?);
            if m["title"] != json!("") {
                line = format!("{line}, {}", word(&m["title"])?);
            }
            if !m["level"].is_null() {
                line = format!("{line} [level {}]", m["level"]);
            }
            lines.push(line);
        }
        for name in row["voices"].as_array().into_iter().flatten() {
            lines.push(format!("  Voice of the faction: {}", word(name)?));
        }
        for pool in row["resources"].as_array().into_iter().flatten() {
            let kind = word(&pool["kind"])?;
            lines.push(format!("  Resource: {kind} = {}", pool["amount"]));
        }
        Ok(lines)
    }

    /// **An officer, a member, a stranger and staff each read of one faction what `+faction` tells
    /// them.** Levels and pools are for officers and staff, the voices for a member too, and somebody
    /// covert is known to themselves and staff alone. The order gives no rank away to those who may not
    /// know it. In the list of all factions none of it is sent.
    #[test]
    fn a_dossier_tells_each_reader_what_the_faction_command_tells_them() -> TestResult {
        let mut tw = enabled_world();
        let names = ["Zoe", "Ada", "Hal", "Cov", "Stranger", "Clerk"];
        let [zoe, ada, hal, cov, stranger, clerk] = names.map(|name| tw.spawn_player(name));
        let god = ObjId(1);
        let voice = tw
            .world_mut()
            .create(ObjKind::Npc, "Old Marrow", god, None)?;
        if let Some(obj) = tw.world_mut().get_mut(clerk) {
            obj.powers.insert(Powers::FACTION_ADMIN);
        }
        for line in [
            format!("@faction/create {GUILD}"),
            format!("@faction/add {GUILD}={zoe}/level:3/title:Dock Boss/vis:public"),
            format!("@faction/add {GUILD}={ada}/level:1/vis:public"),
            format!("@faction/add {GUILD}={hal}/level:2/title:Fixer/vis:officers"),
            format!("@faction/add {GUILD}={cov}/level:1/title:Mole/vis:covert"),
            format!("@faction/principal {GUILD}={voice}"),
            format!("@faction/resource {GUILD}=influence.docks/4"),
        ] {
            tw.exec_ok(god, &line);
        }
        let ranked = json!([["Zoe", 3], ["Hal", 2], ["Ada", 1]]);
        let everybody = json!([["Zoe", 3], ["Hal", 2], ["Ada", 1], ["Cov", 1]]);
        let voices = json!(["Old Marrow"]);
        let pools = json!([{ "kind": "influence.docks", "amount": 4 }]);
        let none = Value::Null;
        for (who, people, speaks, holds) in [
            (zoe, &ranked, &voices, &pools),
            (hal, &ranked, &voices, &pools),
            (ada, &json!([["Ada", null], ["Zoe", null]]), &voices, &none),
            (
                cov,
                &json!([["Ada", null], ["Cov", null], ["Zoe", null]]),
                &voices,
                &none,
            ),
            (
                stranger,
                &json!([["Ada", null], ["Zoe", null]]),
                &none,
                &none,
            ),
            (clerk, &everybody, &voices, &pools),
            (god, &everybody, &voices, &pools),
        ] {
            let row = dossier_of(&mut tw, who)?;
            let shown: Vec<Value> = rows_of(&row["members"])?
                .iter()
                .map(|m| json!([m["name"], m["level"]]))
                .collect();
            check_eq!((who, &json!(shown)), (who, people));
            check_eq!((who, row.get("voices")), (who, Some(speaks)));
            check_eq!((who, row.get("resources")), (who, Some(holds)));
            check_eq!(as_printed(&row)?, printed(&mut tw, who, "+faction"));

            let args = json!({ "sections": ["factions"] });
            let list = pull(&mut tw, who, PORT_NETWORK_FEED, args).ok_or("the feed answers")?;
            let row = &list["factions"]["rows"][0];
            for key in ["members", "voices", "resources"] {
                check_eq!((key, row.get(key)), (key, Some(&Value::Null)));
            }
            check_eq!(row["standing"].get("receipts"), Some(&Value::Null));
        }
        Ok(())
    }

    /// **B-551**: only staff read which faction is hidden, as `+factions` marks it for them, and the power
    /// over factions is enough for that. A member is not told so of their own, and to a stranger there is
    /// none of that name.
    #[test]
    fn only_staff_read_that_a_faction_is_hidden() -> TestResult {
        let mut tw = enabled_world();
        let [member, stranger, clerk] =
            ["Member", "Stranger", "Clerk"].map(|name| tw.spawn_player(name));
        let god = ObjId(1);
        if let Some(obj) = tw.world_mut().get_mut(clerk) {
            obj.powers.insert(Powers::FACTION_ADMIN);
        }
        tw.exec_ok(god, &format!("@faction/create {GUILD}"));
        tw.exec_ok(god, &format!("@faction/add {GUILD}={member}/level:3"));
        for hidden in [false, true] {
            let word = if hidden { "yes" } else { "no" };
            tw.exec_ok(god, &format!("@faction/set {GUILD}=hidden:{word}"));
            for staff in [clerk, god] {
                let row = dossier_of(&mut tw, staff)?;
                check_eq!((staff, &row["is_hidden"]), (staff, &json!(hidden)));
                let events = tw.run(staff, "+factions");
                let said = tw.seen_by(&events, staff).join("\n");
                check_eq!(said.contains("[HIDDEN]"), hidden, "{said}");
            }
            let row = dossier_of(&mut tw, member)?;
            check_eq!(row.get("is_hidden"), Some(&Value::Null));
            check_eq!(dossier_of(&mut tw, stranger)?.is_null(), hidden);
        }
        Ok(())
    }

    /// **The receipts of a standing are the reader's own**, the ten newest, as `+standing` prints them.
    /// Neither an officer of the faction nor staff read anybody else's.
    #[test]
    fn the_receipts_of_a_standing_are_the_readers_own() -> TestResult {
        let mut tw = enabled_world();
        let [ada, boss] = ["Ada", "Boss"].map(|name| tw.spawn_player(name));
        let god = ObjId(1);
        tw.exec_ok(god, &format!("@faction/create {GUILD}"));
        tw.exec_ok(god, &format!("@faction/add {GUILD}={boss}/level:3"));
        let guild = tw
            .world()
            .module_state::<FactionState>()
            .and_then(|st| st.faction_by_name(GUILD))
            .ok_or("the guild")?
            .id;
        for n in 1..=12_i64 {
            tw.set_now(10_000 + n);
            let (cause, reason) = (format!("haul:{n:02}"), format!("Haul {n:02} delivered"));
            with_ctx(&mut tw, |ctx| {
                let effect = StandingEffect {
                    faction: guild,
                    delta: 2,
                };
                mush_faction::record_voidable_standing(
                    ctx,
                    &cause,
                    ada,
                    &[effect],
                    &reason,
                    Some(ada),
                    None,
                )
            })?;
        }
        with_ctx(&mut tw, |ctx| {
            mush_faction::void_standing(ctx, "haul:12", ada, "A mistake")
        })?;
        let row = dossier_of(&mut tw, ada)?;
        check_eq!(row["standing"]["score"], json!(22));
        let receipts = &row["standing"]["receipts"];
        let list = rows_of(receipts)?;
        check_eq!(
            list[0],
            json!({
                "delta": 2,
                "reason": "Haul 12 delivered",
                "cause": "haul:12",
                "is_voided": true,
            })
        );
        check_eq!(list[1]["is_voided"], json!(false));
        check_eq!((list.len(), &receipts["total"]), (10, &json!(12)));
        let as_said: Vec<String> = list
            .iter()
            .map(|r| {
                let text = |key: &str| r[key].as_str().unwrap_or_default().to_owned();
                let void = if r["is_voided"] == json!(true) {
                    " (voided)"
                } else {
                    ""
                };
                format!(
                    "  +{}: {} [{}]{void}",
                    r["delta"],
                    text("reason"),
                    text("cause")
                )
            })
            .collect();
        check_eq!(as_said, printed(&mut tw, ada, "+standing"));

        for who in [boss, god] {
            let theirs = dossier_of(&mut tw, who)?;
            check_eq!(
                (who, &theirs["standing"]["receipts"]["total"]),
                (who, &json!(0))
            );
            check!(!theirs.to_string().contains("haul:"), "{theirs}");
        }
        Ok(())
    }
}
