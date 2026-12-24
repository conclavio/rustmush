//! **Structured port network, relay topology, faction standings, territory
//! control, stances, light-speed envelopes, and receipts of private sales feed** (`port.network`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render discoverable relay links and schedules, active communication principal
//! representation, personal private carriage grants, visible factions, public
//! standings, own faction memberships, territory control records, declared
//! stances, light-speed-safe envelope status, and the reader's receipts of
//! private sales without regex-scraping `+relay`, `+faction`, `+territory`,
//! `+order`, or `+law`.
//!
//! **What a player reads here is never more than `+orders`, `+relay`,
//! `+faction`, `+territory` and `+law` show them.** Where a command already decides who
//! may see a fact, the feed calls that rule. A withheld field is `null`. Staff are
//! whom the command calls staff: `mush_sim::commands::is_admin` for links and
//! orders, `mush_faction::is_admin` for factions, territory and stances.
//! - Relay links are filtered through `mush_propagation::access::discoverable`,
//!   and so are the actor's own carriage grants. A link's hardware, class policy
//!   and capacity go only to staff and to holders of `relay.inspect` on it, and
//!   the registry revision only to staff: it moves when a hidden link is added.
//!   How the operator serves the reader is `mush_propagation::service::standing`,
//!   which the `+relay` board prints, and why is what `+relay/status` prints.
//! - Private carriage grants include ONLY grants naming the actor's own
//!   personal or active represented principals.
//! - Envelopes are orders and reports. Mail, channel and field traffic is left
//!   out, because a channel line is one envelope for each listener.
//! - A sender's row is `mush_propagation::sender_view`, the projection `+orders`
//!   prints. A recipient never sees an envelope before it arrives, and then reads
//!   its text, marked as another person's words. The sender of an
//!   order is named only when `mush_propagation::attribution` names them to the
//!   actor. The recipient of an order the actor sent goes only to staff: `+orders`
//!   prints none, and a name that came and went would follow their movement.
//! - Hidden factions, covert control records, and covert structural edges are
//!   filtered through `FactionState::faction_listed`,
//!   `FactionState::control_visible` and
//!   `FactionState::visibility_passes`, stances through
//!   `mush_faction::side_listed`. The backing organization, the strength of a hold,
//!   the exact dates and the visibility labels go only to staff, except that a
//!   member is told that their own membership is covert.
//! - The members, the voices and the pools of a faction are what `mush_faction::dossier` tells
//!   the reader, as `+faction` prints them, and they come only with the faction that the request
//!   names. So do the receipts of a standing, which are the reader's own and nobody else's. Only
//!   staff are told that a faction is hidden, as in `+factions`.
//! - Faction ids and stance keys go only to staff. They are handed out in order, so
//!   a gap would tell of a hidden faction. A player's rows go by name, as the
//!   commands do, and a player asks for one with the `faction` parameter.
//! - Receipts of private sales are the reader's own copies. Who the other party was, and whether they
//!   lacked the papers, is what `crate::port::law_report::report_terms` tells the reader, which
//!   `+law/report` asks too.
//! - The pairs of the lunar foundry are the reader's own, and how many there are goes to its officials
//!   there. `relay_foundry.rs` has the rules. No section says a word about the other half of a pair.
//! - The Isidis operation is what `+operation` prints for everybody. What the reader may do for it is
//!   the answer of the commands that take a job or sell into a bid.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.network`.

mod envelopes;
mod factions;
mod isidis_operation;
pub(crate) mod law_receipts;
mod my_memberships;
mod regions;
mod relay_fleet;
pub(crate) mod relay_foundry;
mod relays;
mod stances;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{HookReadContext, ObjId, QueryHandler, World};
use mush_faction::FactionState;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::Value;

use self::envelopes::build_envelopes_json;
use self::factions::build_factions_json;
use self::isidis_operation::build_isidis_operation_json;
use self::law_receipts::build_law_receipts_json;
use self::my_memberships::build_memberships_section;
use self::regions::build_regions_json;
use self::relay_fleet::build_relay_fleet_json;
use self::relay_foundry::build_relay_foundry_json;
use self::relays::build_relays_section;
use self::stances::build_stances_json;
use crate::port_feed_wire::{
    Sections, decode_closed_params, disabled_frame, enabled_store, open_port_frame, panel_reply,
};

/// Pulled panel feed returning live relay network topology/schedules, factions,
/// standings, territory control, stances, and light-speed-safe envelopes.
pub const PORT_NETWORK_FEED: &str = "port.network";

/// Schema version for `port.network`.
pub const PORT_NETWORK_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 10] = [
    "relays",
    "envelopes",
    "factions",
    "my_memberships",
    "regions",
    "stances",
    "law_receipts",
    "relay_foundry",
    "relay_fleet",
    "isidis_operation",
];

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortNetworkParams {
    #[serde(default)]
    include_terminal_envelopes: Option<bool>,
    /// One faction by name or alias, as `+faction <name>` takes it.
    #[serde(default)]
    faction: Option<String>,
    /// One faction by number, for staff.
    #[serde(default)]
    faction_id: Option<u64>,
    #[serde(default)]
    region_id: Option<u64>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.network` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    law_receipts::register(reg)?;
    relay_foundry::register(reg)?;
    drop(reg.panel_feed(PORT_NETWORK_FEED)?);
    reg.query_handler(PORT_NETWORK_FEED, Arc::new(PortNetworkQuery))?;
    Ok(())
}

struct PortNetworkQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port network query.";
    let parsed: PortNetworkParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    // Refused whatever the number, so that it cannot be used to try ids.
    if parsed.faction_id.is_some() && !mush_faction::is_admin(w, actor) {
        return Err(RichText::plain(BAD_QUERY));
    }
    let data = build_port_network_frame(ctx, w, actor, &parsed);
    panel_reply(
        PORT_NETWORK_FEED,
        params,
        data,
        "Port network payload too large.",
    )
}

impl QueryHandler for PortNetworkQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
    }
}

/// Build the structured `port.network` keyframe JSON for `actor`.
#[must_use]
fn build_port_network_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortNetworkParams,
) -> Value {
    if enabled_store(w).is_none() {
        return disabled_frame(PORT_NETWORK_FEED, PORT_NETWORK_SCHEMA_VERSION);
    }
    let (mut frame, _) = open_port_frame(
        w,
        actor,
        PORT_NETWORK_FEED,
        PORT_NETWORK_SCHEMA_VERSION,
        &params.sections,
    );
    // Each section asks the staff test of the command it mirrors.
    let sim_staff = mush_sim::commands::is_admin(w, actor);
    let is_staff = mush_faction::is_admin(w, actor);
    let none = FactionState::default();
    let state = w.module_state::<FactionState>().unwrap_or(&none);

    frame.section("relays", || build_relays_section(w, actor, sim_staff));
    frame.section("envelopes", || {
        let include_terminal = params.include_terminal_envelopes.unwrap_or(false);
        build_envelopes_json(w, actor, sim_staff, include_terminal)
    });
    frame.section("factions", || {
        build_factions_json(w, state, actor, is_staff, params)
    });
    frame.section("my_memberships", || {
        build_memberships_section(state, actor, is_staff)
    });
    frame.section("regions", || {
        build_regions_json(w, state, actor, is_staff, params.region_id)
    });
    frame.section("stances", || build_stances_json(w, state, actor, is_staff));
    frame.section("law_receipts", || build_law_receipts_json(w, actor));
    frame.section("relay_foundry", || build_relay_foundry_json(ctx, w, actor));
    frame.section("relay_fleet", || build_relay_fleet_json(w, actor));
    let detached = HookReadContext::without_typed_state(w, crate::NS);
    frame.section("isidis_operation", || {
        build_isidis_operation_json(ctx.unwrap_or(&detached), actor)
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{Flags, ObjKind, Powers};
    use mush_faction::{
        ControlKind, ControlRecord, EdgeKind, Faction, FactionEdge, FactionId, FactionMembership,
        FactionModule, Region, RegionId, Stance, StanceRow, StanceSide, Visibility,
    };
    use mush_org::OrgId;
    use mush_propagation::PropagationModule;
    use mush_proto::PanelFrameKind;
    use serde_json::json;
    use smol_str::SmolStr;

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows as rows_of};
    use crate::port_network_feed::factions::MAX_FACTIONS;
    use crate::port_network_feed::regions::MAX_REGIONS;
    use crate::port_network_feed::stances::MAX_STANCES;

    pub(crate) type TestResult = Result<(), Box<dyn std::error::Error>>;

    pub(crate) fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_org::OrgModule::new()),
            Box::new(FactionModule::new()),
            Box::new(mush_sim::SimulationModule::new()),
            Box::new(PropagationModule::new()),
            Box::new(mush_npc::NpcModule::new()),
            Box::new(crate::TacsimRuleset::with_config(cfg)),
        ])
    }

    /// A request for every section.
    pub(crate) fn every() -> PortNetworkParams {
        PortNetworkParams {
            sections: Sections::default().or_all(&SECTIONS),
            ..Default::default()
        }
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortNetworkQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_NETWORK_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_NETWORK_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_NETWORK_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Dish", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortNetworkQuery;

        check!(
            handler
                .query(w, alice, &json!({ "bogus_flag": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "include_terminal_envelopes": true,
                        "faction": "Freeport Guild",
                        "region_id": 1
                    })
                )
                .is_ok()
        );
        // Faction numbers are for staff: a player could try them one by one.
        let by_number = json!({ "faction_id": 1 });
        check!(handler.query(w, alice, &by_number).is_err());
        check!(handler.query(w, ObjId(1), &by_number).is_ok());
        Ok(())
    }

    #[test]
    fn hides_hidden_factions_covert_control_and_covert_edges_from_outsiders() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        if let Some(fstate) = tw.world_mut().module_state_mut::<FactionState>() {
            let mut pub_fac = Faction::new(FactionId(1), "Freeport Guild");
            pub_fac.edges.push(FactionEdge {
                kind: EdgeKind::FrontFor,
                to: FactionId(2),
                visibility: Visibility::Covert,
                note: String::new(),
            });
            let mut hidden_fac = Faction::new(FactionId(2), "Shadow Cabal");
            hidden_fac.hidden = true;
            fstate.factions.insert(FactionId(1), pub_fac);
            fstate.factions.insert(FactionId(2), hidden_fac);

            // Alice is a member of the hidden faction; Bob is not.
            fstate.members.insert(
                (alice, FactionId(2)),
                FactionMembership {
                    character: alice,
                    faction: FactionId(2),
                    title: SmolStr::new("Agent"),
                    level: 2,
                    visibility: Visibility::Covert,
                    since: 100,
                },
            );

            let region = Region {
                id: RegionId(10),
                name: SmolStr::new("Ceres Docks"),
                note: String::new(),
                zones: Vec::new(),
                atlas: Some("ceres".to_owned()),
            };
            fstate.regions.insert(RegionId(10), region);
            fstate.control.insert(
                RegionId(10),
                vec![
                    ControlRecord {
                        region: RegionId(10),
                        faction: FactionId(1),
                        kind: ControlKind::DeFacto,
                        strength: 4,
                        contested_by: Vec::new(),
                        visibility: Visibility::Public,
                        since_ic: 1_000,
                    },
                    ControlRecord {
                        region: RegionId(10),
                        faction: FactionId(2),
                        kind: ControlKind::Covert,
                        strength: 3,
                        contested_by: Vec::new(),
                        visibility: Visibility::Covert,
                        since_ic: 1_200,
                    },
                ],
            );

            // Public stance between two public factions vs stance involving hidden faction.
            fstate.stances.insert(
                (
                    StanceSide::Faction(FactionId(1)),
                    StanceSide::Faction(FactionId(2)),
                ),
                StanceRow {
                    from: StanceSide::Faction(FactionId(1)),
                    to: StanceSide::Faction(FactionId(2)),
                    stance: Stance::Hostile,
                    declared_by: alice,
                    at: 500,
                },
            );
        }

        let w = &tw.engine().world;
        let bob_frame = build_port_network_frame(None, w, bob, &every());
        check_eq!(
            bob_frame["factions"]["rows"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(
            bob_frame["factions"]["rows"][0]["name"],
            json!("Freeport Guild")
        );
        check_eq!(
            bob_frame["factions"]["rows"][0]["edges"]
                .as_array()
                .map(Vec::len),
            Some(0)
        );
        check_eq!(
            bob_frame["regions"]["rows"][0]["control"]
                .as_array()
                .map(Vec::len),
            Some(1)
        );
        check_eq!(
            bob_frame["stances"]["rows"].as_array().map(Vec::len),
            Some(0)
        );

        // Alice is an officer of Shadow Cabal, so she sees both factions and the
        // stance referencing it, plus her own membership and its covert hold (B-519).
        let alice_frame = build_port_network_frame(None, w, alice, &every());
        check_eq!(
            alice_frame["factions"]["rows"].as_array().map(Vec::len),
            Some(2)
        );
        check_eq!(
            alice_frame["my_memberships"]["rows"]
                .as_array()
                .map(Vec::len),
            Some(1)
        );
        check_eq!(
            alice_frame["stances"]["rows"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(
            alice_frame["regions"]["rows"][0]["control"]
                .as_array()
                .map(Vec::len),
            Some(2)
        );
        Ok(())
    }

    /// B-524: what only `@faction/show` prints goes only to staff.
    #[test]
    fn the_backer_of_a_faction_and_the_strength_of_a_hold_are_for_staff() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        let mut guild = Faction::new(FactionId(1), "Freeport Guild");
        guild.org = Some(OrgId(77));
        state.factions.insert(FactionId(1), guild);
        state.regions.insert(
            RegionId(10),
            Region {
                id: RegionId(10),
                name: SmolStr::new("Ceres Docks"),
                note: String::new(),
                zones: Vec::new(),
                atlas: None,
            },
        );
        state.control.insert(
            RegionId(10),
            vec![ControlRecord {
                region: RegionId(10),
                faction: FactionId(1),
                kind: ControlKind::DeFacto,
                strength: 4,
                contested_by: Vec::new(),
                visibility: Visibility::Public,
                since_ic: 1_000,
            }],
        );
        let w = &tw.engine().world;
        let player = build_port_network_frame(None, w, alice, &every());
        let hold = &player["regions"]["rows"][0]["control"][0];
        check_eq!(hold["faction_name"], json!("Freeport Guild"));
        check!(hold["since_date_text"].is_string(), "{hold}");
        for withheld in ["strength", "visibility", "since_ic"] {
            check!(hold[withheld].is_null(), "{withheld}: {hold}");
        }
        check!(
            player["factions"]["rows"][0]["organization_id"].is_null(),
            "{player}"
        );

        check!(player["factions"]["rows"][0]["id"].is_null(), "{player}");
        check!(hold["faction_id"].is_null(), "{hold}");

        // Staff here are whom `+faction` calls staff: the power is enough.
        if let Some(obj) = tw.world_mut().get_mut(alice) {
            obj.powers.insert(Powers::FACTION_ADMIN);
        }
        let w = &tw.engine().world;
        for who in [ObjId(1), alice] {
            let staff = build_port_network_frame(None, w, who, &every());
            check_eq!(staff["factions"]["rows"][0]["id"], json!(1));
            check_eq!(staff["factions"]["rows"][0]["organization_id"], json!(77));
            let hold = &staff["regions"]["rows"][0]["control"][0];
            check_eq!(hold["strength"], json!(4));
            check_eq!(hold["faction_id"], json!(1));
        }
        Ok(())
    }

    /// Each list of factions has its cap. A hidden faction, and a stance towards it, is in no count.
    /// A member reads the faction's intelligence from the level the faction set.
    #[test]
    fn faction_lists_are_cut_at_their_caps_and_count_only_what_is_listed() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for id in 1..=70 {
            let mut row = Faction::new(FactionId(id), &format!("House {id:02}"));
            row.hidden = id == 70;
            row.intel_level = 3;
            state.factions.insert(FactionId(id), row);
            state.regions.insert(
                RegionId(id),
                Region {
                    id: RegionId(id),
                    name: SmolStr::new(format!("Region {id:02}")),
                    note: String::new(),
                    zones: Vec::new(),
                    atlas: None,
                },
            );
        }
        for (id, level) in [(1, 2), (2, 3)] {
            state.members.insert(
                (alice, FactionId(id)),
                FactionMembership {
                    character: alice,
                    faction: FactionId(id),
                    title: SmolStr::new("Agent"),
                    level,
                    visibility: Visibility::Public,
                    since: 100,
                },
            );
        }
        let side = |id| StanceSide::Faction(FactionId(id));
        for from in 1..=2 {
            for to in 3..=70 {
                state.stances.insert(
                    (side(from), side(to)),
                    StanceRow {
                        from: side(from),
                        to: side(to),
                        stance: Stance::Hostile,
                        declared_by: alice,
                        at: 500,
                    },
                );
            }
        }
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        for (name, sent, total) in [
            ("factions", MAX_FACTIONS, 69),
            ("regions", MAX_REGIONS, 70),
            ("stances", MAX_STANCES, 134),
        ] {
            let list = &frame[name];
            check_eq!((name, rows_of(list)?.len()), (name, sent));
            check_eq!((name, &list["total"]), (name, &json!(total)));
            check_eq!((name, &list["truncated"]), (name, &json!(true)));
        }
        check!(!frame.to_string().contains("House 70"), "{frame}");
        let mut reads: Vec<Value> = rows_of(&frame["my_memberships"])?
            .iter()
            .map(|row| json!([row["faction_name"], row["can_read_intel"]]))
            .collect();
        reads.sort_by_key(Value::to_string);
        check_eq!(
            reads,
            [json!(["House 01", false]), json!(["House 02", true])]
        );
        // `+intel` prints what the second has on file, and not that the first has anything.
        let host = tw.world_mut().module_state_mut::<mush_npc::NpcHostState>();
        let intel = &mut host.ok_or("the npc module is composed")?.intel;
        for id in 1..=2 {
            intel.file(mush_npc::IntelRecord {
                informant: ObjId(1),
                principal: mush_faction::Principal::faction(FactionId(id)),
                subject: ObjId(1),
                subject_name: "A trader".to_owned(),
                kind: mush_npc::IntelKind::Arrived,
                detail: format!("seen by House {id:02}"),
                room_name: String::new(),
                provenance: "seen".to_owned(),
                ts: 0,
            })?;
        }
        let said = format!("{:?}", tw.run(alice, "+intel"));
        check!(said.contains("seen by House 02"), "{said}");
        check!(!said.contains("House 01"), "{said}");
        Ok(())
    }

    /// The reader's own stances and regions come first. A covert hold of their own faction, which
    /// only staff may see, moves nothing: the order would tell a member of it.
    #[test]
    fn the_order_of_a_list_tells_no_more_than_its_rows() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for (id, name) in [(1, "Freeport Guild"), (2, "Dock Union"), (3, "Lamp Trust")] {
            state
                .factions
                .insert(FactionId(id), Faction::new(FactionId(id), name));
        }
        state.members.insert(
            (alice, FactionId(3)),
            FactionMembership {
                character: alice,
                faction: FactionId(3),
                title: SmolStr::new("Agent"),
                level: 1,
                visibility: Visibility::Public,
                since: 100,
            },
        );
        let side = |id| StanceSide::Faction(FactionId(id));
        for (from, to) in [(side(1), side(2)), (side(2), side(3))] {
            state.stances.insert(
                (from, to),
                StanceRow {
                    from,
                    to,
                    stance: Stance::Hostile,
                    declared_by: alice,
                    at: 500,
                },
            );
        }
        for (id, name, visibility) in [
            (10, "Aft Docks", None),
            (11, "Bore Four", Some(Visibility::Covert)),
            (12, "Core Ring", Some(Visibility::Public)),
        ] {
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
            let held = visibility.map(|visibility| ControlRecord {
                region: RegionId(id),
                faction: FactionId(3),
                kind: ControlKind::DeFacto,
                strength: 4,
                contested_by: Vec::new(),
                visibility,
                since_ic: 1_000,
            });
            state
                .control
                .insert(RegionId(id), held.into_iter().collect());
        }
        let w = &tw.engine().world;
        let frame = build_port_network_frame(None, w, alice, &every());
        let names: Vec<&Value> = rows_of(&frame["regions"])?
            .iter()
            .map(|row| &row["name"])
            .collect();
        check_eq!(
            names,
            [
                &json!("Core Ring"),
                &json!("Aft Docks"),
                &json!("Bore Four")
            ]
        );
        let first = &frame["stances"]["rows"][0];
        check_eq!(first["to"]["name"], json!("Lamp Trust"));
        check_eq!(name_faults(&frame), Vec::<String>::new());
        Ok(())
    }
}
