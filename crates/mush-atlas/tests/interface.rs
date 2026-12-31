//! S6 (doc 14 §4.6): the receptionist's and the bus-watcher's interfaces over
//! the lot, invoked as a player and as staff — the A lens (authority is the
//! asker's), the M lens (a read writes nothing), and the answers themselves.

use std::sync::{Arc, Mutex};

use mush_atlas::{AtlasModule, AtlasState, starter};
use mush_content::{Appliers, ContentModule};
use mush_core::module::{EventHook, HookPoint, HookReadContext, ModError, Perceive, Registrar};
use mush_core::{
    AbilityCall, Ctx, Flags, GOD, GameModule, InterfaceError, InterfaceReply, LIMBO, ObjId,
    ObjKind, Outbox, ParsedArgs, Powers, SwitchSet,
};
use mush_sim::SimulationModule;
use mush_testkit::TestWorld;
use smol_str::SmolStr;

fn modules() -> Vec<Box<dyn GameModule>> {
    let mut appliers = Appliers::new();
    mush_atlas::register_appliers(&mut appliers).expect("atlas appliers");
    mush_npc::content::register_appliers(&mut appliers).expect("npc appliers");
    let content = ContentModule::new()
        .with_appliers(appliers)
        .with_boot_packs(starter::packs().expect("the shipped packs load"));
    vec![
        Box::new(mush_npc::NpcModule::new()),
        Box::new(SimulationModule::new()),
        Box::new(AtlasModule::new().with_shelf(starter::packs().expect("shelf"))),
        Box::new(content),
    ]
}

fn lot() -> TestWorld {
    TestWorld::with_modules(modules())
}

fn named(tw: &TestWorld, kind: ObjKind, name: &str) -> ObjId {
    tw.world()
        .iter()
        .find(|o| o.kind == kind && o.name == name)
        .map(|o| o.id)
        .unwrap_or_else(|| panic!("no {kind:?} named {name}"))
}

/// Invoke one interface ability the way the NPC runtime does: in a command
/// context whose actor is the asker.
fn invoke(
    tw: &mut TestWorld,
    provider: &str,
    npc: ObjId,
    asker: ObjId,
    ability: &str,
    input: serde_json::Value,
) -> Result<InterfaceReply, InterfaceError> {
    let engine = tw.engine_mut();
    let provider = engine
        .registry
        .interface_provider(provider)
        .unwrap_or_else(|| panic!("no provider {provider}"));
    let mut out = Outbox::new();
    let mut ctx = Ctx {
        w: &mut engine.world,
        actor: asker,
        switches: SwitchSet::default(),
        args: ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: Some(SmolStr::new("npc")),
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    provider.invoke(&mut ctx, AbilityCall { npc, asker }, ability, &input)
}

#[test]
fn the_packs_name_the_providers_the_server_composes() {
    let tw = lot();
    let susie = named(&tw, ObjKind::Npc, "Susie");
    let profile = tw
        .world()
        .attr(susie, mush_npc::PROFILE_ATTR)
        .and_then(|a| a.as_json())
        .map(|v| serde_json::from_value::<mush_npc::AgentProfile>(v.clone()).expect("profile"))
        .expect("Susie's profile");
    assert_eq!(profile.interfaces, vec![SmolStr::new("atlas")]);
    for id in ["atlas", "travel", "help"] {
        assert!(
            tw.registry().interface_provider(id).is_some(),
            "{id} is composed"
        );
    }
    // Every id the packs name is one the full server composes.
    let composed = [
        "atlas", "weather", "travel", "market", "build", "rules", "request", "help",
    ];
    for o in tw.world().iter().filter(|o| o.kind == ObjKind::Npc) {
        if let Some(p) = tw
            .world()
            .attr(o.id, mush_npc::PROFILE_ATTR)
            .and_then(|a| a.as_json())
            .and_then(|v| serde_json::from_value::<mush_npc::AgentProfile>(v.clone()).ok())
        {
            for id in &p.interfaces {
                assert!(composed.contains(&id.as_str()), "{}: {id}", o.name);
            }
        }
    }
    let state = tw.world().module_state::<AtlasState>().expect("atlas");
    assert!(!state.records.neighborhoods.is_empty());
}

#[test]
fn the_receptionist_describes_the_lot_with_the_askers_eyes() {
    let mut tw = lot();
    let susie = named(&tw, ObjKind::Npc, "Susie");
    let lobby = named(&tw, ObjKind::Room, "Lobby");
    let rae = tw.spawn_player("Rae");
    tw.world_mut()
        .move_to(rae, lobby)
        .expect("Rae to the lobby");
    tw.world_mut()
        .move_to(GOD, lobby)
        .expect("staff to the lobby");
    // A player: the restricted Production Office is not in the answer.
    let reply = invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "atlas.describe",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert!(reply.text.contains("Coffee Shop"), "{}", reply.text);
    assert!(
        !reply.text.contains("Production Office"),
        "hidden from a player:\n{}",
        reply.text
    );
    // Staff, from the same lore and the same NPC: it is there.
    let reply = invoke(
        &mut tw,
        "atlas",
        susie,
        GOD,
        "atlas.describe",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert!(
        reply.text.contains("Production Office"),
        "shown to staff:\n{}",
        reply.text
    );
    // A place the player may not name is refused in +atlas's words.
    let err = invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "atlas.describe",
        serde_json::json!({ "place": "Atlantis" }),
    )
    .expect_err("no such place");
    assert!(matches!(err, InterfaceError::Refused(m) if m.contains("Atlantis")));
    // An unknown ability is unknown.
    assert!(matches!(
        invoke(
            &mut tw,
            "atlas",
            susie,
            rae,
            "atlas.burn",
            serde_json::json!({})
        ),
        Err(InterfaceError::Unknown(_))
    ));
}

#[test]
fn who_nearby_is_the_room_as_the_asker_sees_it() {
    let mut tw = lot();
    let susie = named(&tw, ObjKind::Npc, "Susie");
    let lobby = named(&tw, ObjKind::Room, "Lobby");
    let rae = tw.spawn_player("Rae");
    let kit = tw.spawn_player("Kit");
    let ghost = tw.spawn_player("Ghost");
    for p in [rae, kit, ghost] {
        tw.world_mut().move_to(p, lobby).expect("to the lobby");
    }
    tw.world_mut()
        .set_flag(ghost, Flags::DARK, true)
        .expect("dark");
    let reply = invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "who.nearby",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert!(reply.text.contains("Kit"), "{}", reply.text);
    assert!(
        reply.text.contains("Susie"),
        "the NPC herself is present: {}",
        reply.text
    );
    assert!(
        !reply.text.contains("Ghost"),
        "a DARK player is absent: {}",
        reply.text
    );
    assert!(
        !reply.text.contains("Rae"),
        "the asker is not listed to themself: {}",
        reply.text
    );
}

#[test]
fn the_bus_watcher_knows_where_the_bus_is_and_the_askers_own_journey() {
    let mut tw = lot();
    let regina = named(&tw, ObjKind::Npc, "Regina");
    let forecourt = named(&tw, ObjKind::Room, "Forecourt & Bus Stop");
    let rae = tw.spawn_player("Rae");
    tw.world_mut()
        .move_to(rae, forecourt)
        .expect("Rae to the forecourt");
    // Before the first tick nothing has left its stop; the answer says so.
    let reply = invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.next",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert!(
        reply.text.contains("Nothing is on the road"),
        "{}",
        reply.text
    );
    // The bus departs on its schedule.
    for t in [30i64, 60, 120, 240] {
        tw.set_now(t);
        let _ = tw.fire_due(t * 1000);
    }
    let reply = invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.next",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert!(reply.text.contains("Studio Tour Bus"), "{}", reply.text);
    let reply = invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.status",
        serde_json::json!({}),
    )
    .expect("an answer");
    assert_eq!(reply.text, "You are not traveling.");
    let reply = invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.next",
        serde_json::json!({ "carrier": "zeppelin" }),
    )
    .expect("an answer");
    assert!(reply.text.contains("Nothing called"), "{}", reply.text);
}

#[test]
fn a_read_writes_nothing() {
    let mut tw = lot();
    let susie = named(&tw, ObjKind::Npc, "Susie");
    let regina = named(&tw, ObjKind::Npc, "Regina");
    let lobby = named(&tw, ObjKind::Room, "Lobby");
    let rae = tw.spawn_player("Rae");
    tw.world_mut()
        .move_to(rae, lobby)
        .expect("Rae to the lobby");
    let _ = tw.engine_mut().take_module_ops();
    let before = tw.world().iter().count();
    invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "atlas.describe",
        serde_json::json!({}),
    )
    .expect("describe");
    invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "who.nearby",
        serde_json::json!({}),
    )
    .expect("who");
    invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.next",
        serde_json::json!({}),
    )
    .expect("next");
    invoke(
        &mut tw,
        "travel",
        regina,
        rae,
        "travel.status",
        serde_json::json!({}),
    )
    .expect("status");
    let ops = tw.engine_mut().take_module_ops();
    assert!(ops.is_empty(), "a read persisted nothing: {ops:?}");
    assert_eq!(tw.world().iter().count(), before, "a read made nothing");
}

#[test]
fn atlas_describe_staff_view_is_private_while_mortal_view_is_public() {
    let mut tw = lot();
    let susie = named(&tw, ObjKind::Npc, "Susie");
    let lobby = named(&tw, ObjKind::Room, "Lobby");
    let rae = tw.spawn_player("Rae");
    tw.world_mut().move_to(rae, lobby).expect("rae");
    tw.world_mut().move_to(GOD, lobby).expect("god");

    let mortal = invoke(
        &mut tw,
        "atlas",
        susie,
        rae,
        "atlas.describe",
        serde_json::json!({}),
    )
    .expect("mortal describe");
    assert_eq!(
        mortal.audience,
        mush_core::ReplyAudience::Room,
        "mortal atlas.describe stays public to the room"
    );
    assert!(
        !mortal.text.contains("Production Office"),
        "mortal view excludes restricted rooms: {}",
        mortal.text
    );

    let staff = invoke(
        &mut tw,
        "atlas",
        susie,
        GOD,
        "atlas.describe",
        serde_json::json!({}),
    )
    .expect("staff describe");
    assert_eq!(
        staff.audience,
        mush_core::ReplyAudience::Asker,
        "staff atlas.describe must be private so restricted rooms are not spoken aloud to mortals"
    );
}

// ---------------------------------------------------------------------------
// Who the map says is where
// ---------------------------------------------------------------------------

/// Hides the first person of each pair from the second one: the seam that a game with a stealth
/// rule registers.
#[derive(Clone, Default)]
struct Cloaks(Arc<Mutex<Vec<(ObjId, ObjId)>>>);

impl EventHook for Cloaks {
    fn perceives(&self, _: &HookReadContext<'_>, observer: ObjId, subject: ObjId) -> Perceive {
        if self.0.lock().expect("lock").contains(&(subject, observer)) {
            Perceive::Conceal
        } else {
            Perceive::Abstain
        }
    }

    fn is_concealed(&self, _: &HookReadContext<'_>, subject: ObjId) -> bool {
        self.0.lock().expect("lock").iter().any(|c| c.0 == subject)
    }
}

impl GameModule for Cloaks {
    fn name(&self) -> &'static str {
        "cloaks"
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        reg.hook(HookPoint::Perceive, Arc::new(self.clone()));
        Ok(())
    }
}

/// The lot with Rae in the Coffee Shop, and Kit and Bo in the Backlot next to it.
struct Seen {
    tw: TestWorld,
    cloaks: Cloaks,
    rae: ObjId,
    kit: ObjId,
    backlot: ObjId,
}

fn seen() -> Seen {
    let cloaks = Cloaks::default();
    let mut all = modules();
    all.push(Box::new(cloaks.clone()));
    let mut tw = TestWorld::with_modules(all);
    let shop = named(&tw, ObjKind::Room, "Coffee Shop");
    let backlot = named(&tw, ObjKind::Room, "Backlot");
    let karen = named(&tw, ObjKind::Npc, "Karen Smith");
    let [rae, kit, bo] = ["Rae", "Kit", "Bo"].map(|name| tw.spawn_player(name));
    for (who, room) in [(karen, LIMBO), (rae, shop), (kit, backlot), (bo, backlot)] {
        tw.world_mut().move_to(who, room).expect("to the room");
    }
    Seen {
        tw,
        cloaks,
        rae,
        kit,
        backlot,
    }
}

impl Seen {
    fn flag(&mut self, what: ObjId, flag: Flags) {
        self.tw.world_mut().set_flag(what, flag, true).expect("set");
    }

    fn power(&mut self, power: Powers) {
        let rae = self.tw.world_mut().get_mut(self.rae).expect("Rae");
        rae.powers.insert(power);
    }

    /// Whom `lines` name in `room`.
    fn listed(lines: &str, room: &str) -> Vec<String> {
        let line = lines
            .lines()
            .find(|l| l.get(3..).is_some_and(|l| l.starts_with(room)));
        let line = line.unwrap_or_else(|| panic!("no row of {room}: {lines}"));
        let names = line.split_once(" — ").map_or("", |(_, names)| names);
        let names = names.split(", ").filter(|n| !n.is_empty());
        names.map(str::to_string).collect()
    }

    /// Whom `+atlas` names in `room` for Rae.
    fn on_map(&mut self, room: &str) -> Vec<String> {
        let events = self.tw.run(self.rae, "+atlas");
        Self::listed(&self.tw.seen_by(&events, self.rae).join("\n"), room)
    }

    fn ask(&mut self, ability: &str) -> InterfaceReply {
        let susie = named(&self.tw, ObjKind::Npc, "Susie");
        let nothing = serde_json::json!({});
        invoke(&mut self.tw, "atlas", susie, self.rae, ability, nothing).expect("an answer")
    }
}

/// **The map names the people that a look into the room would show**, and nobody of a dark room.
#[test]
fn a_dark_room_has_nobody_on_the_map() {
    let mut s = seen();
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo"]);
    s.flag(s.backlot, Flags::DARK);
    assert_eq!(s.on_map("Backlot"), [""; 0]);
    // Rae walks in. A dark room shows its people to nobody inside either, but Rae still knows of Rae.
    s.tw.world_mut().move_to(s.rae, s.backlot).expect("in");
    assert_eq!(s.on_map("Backlot"), ["Rae (you)"]);
    let said = s.ask("who.nearby").text;
    assert_eq!(said, "No one else is in Backlot right now.");
}

/// **An opaque room shows its people from inside only.**
#[test]
fn an_opaque_room_has_nobody_on_the_map_from_outside() {
    let mut s = seen();
    s.flag(s.backlot, Flags::OPAQUE);
    assert_eq!(s.on_map("Backlot"), [""; 0]);
    s.tw.world_mut().move_to(s.rae, s.backlot).expect("in");
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo", "Rae (you)"]);
    assert_eq!(s.ask("who.nearby").text, "In Backlot: Kit, Bo.");
}

/// **Whom a `Perceive` hook hides from the reader is not on the reader's map**, in the next room or
/// in the same one.
#[test]
fn a_person_hidden_by_a_hook_is_not_on_the_map() {
    let mut s = seen();
    s.cloaks.0.lock().expect("lock").push((s.kit, s.rae));
    assert_eq!(s.on_map("Backlot"), ["Bo"]);
    s.tw.world_mut().move_to(s.rae, s.backlot).expect("in");
    assert_eq!(s.on_map("Backlot"), ["Bo", "Rae (you)"]);
    assert_eq!(s.ask("who.nearby").text, "In Backlot: Bo.");
}

/// **Staff sight is that of `look`**: `SEE_HIDDEN` shows the dark person, and the people of the dark
/// room and of the opaque one. Whoever a hook hides stays hidden.
#[test]
fn staff_who_see_hidden_things_see_them_on_the_map() {
    let mut s = seen();
    s.flag(s.backlot, Flags::DARK);
    s.flag(s.backlot, Flags::OPAQUE);
    s.flag(s.kit, Flags::DARK);
    assert_eq!(s.on_map("Backlot"), [""; 0]);
    s.power(Powers::SEE_HIDDEN);
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo"]);
    s.cloaks.0.lock().expect("lock").push((s.kit, s.rae));
    assert_eq!(s.on_map("Backlot"), ["Bo"]);
}

/// **What the receptionist says aloud has nobody whom the listeners may not see**, though the asker
/// sees them on a map of their own.
#[test]
fn a_hidden_person_is_not_said_aloud() {
    let mut s = seen();
    s.power(Powers::SEE_HIDDEN);
    s.flag(s.kit, Flags::DARK);
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo"]);
    let aloud = |s: &mut Seen| {
        let reply = s.ask("atlas.describe");
        assert_eq!(reply.audience, mush_core::ReplyAudience::Room);
        Seen::listed(&reply.text, "Backlot")
    };
    assert_eq!(aloud(&mut s), ["Bo"]);
    s.flag(s.backlot, Flags::OPAQUE);
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo"]);
    assert_eq!(aloud(&mut s), [""; 0]);

    // Kit is hidden from Bo and not from Rae: Bo may be listening.
    let mut s = seen();
    let bo = named(&s.tw, ObjKind::Player, "Bo");
    s.cloaks.0.lock().expect("lock").push((s.kit, bo));
    assert_eq!(s.on_map("Backlot"), ["Kit", "Bo"]);
    assert_eq!(aloud(&mut s), ["Bo"]);
}

/// **A row has eight names at most**, and those who are not shown take no place in it.
#[test]
fn a_row_of_the_map_has_eight_names_at_most() {
    let mut s = seen();
    s.flag(s.kit, Flags::DARK);
    for n in 1..=8 {
        let one = s.tw.spawn_player(&format!("P{n}"));
        s.tw.world_mut().move_to(one, s.backlot).expect("in");
    }
    let row = ["Bo", "P1", "P2", "P3", "P4", "P5", "P6", "P7", "…"];
    assert_eq!(s.on_map("Backlot"), row);
}
