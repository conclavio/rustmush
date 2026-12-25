//! End-to-end command-layer tests driving the public API only: a real
//! `World`, the real `Registry` with every core command, and the treaty
//! ruling 5 dispatch pipeline — the M0 exit criterion
//! ("@dig/@desc/look/say/pose/movement in in-process tests").

use mush_core::{
    AliasOutcome, AliasStage, Attr, AttrFlags, Audience, Flags, GOD, LIMBO, ObjId, ObjKind, Outbox,
    Powers, Registry, World, dispatch, register_core_commands,
};
use mush_proto::{NarrativeKind, OutputEvent};

/// A store-less lens for this harness: it holds no engine and never has, so
/// it names `Test` rather than reaching for a store-less twin.
const DETACHED: mush_core::TypedStateLens<'static> =
    mush_core::TypedStateLens::Detached(mush_core::DetachedTypedState::Test);

/// A world with the core commands, a wizardly God, a builder Bob, and a
/// plain player Ann — everyone starting in Limbo.
struct Game {
    w: World,
    reg: Registry,
    ann: ObjId,
    bob: ObjId,
}

impl Game {
    fn new() -> Game {
        let mut w = World::new_minimal();
        let ann = w.create(ObjKind::Player, "Ann", GOD, Some(LIMBO)).unwrap();
        let bob = w.create(ObjKind::Player, "Bob", GOD, Some(LIMBO)).unwrap();
        w.set_flag(bob, Flags::BUILDER, true).unwrap();
        let mut reg = Registry::new();
        register_core_commands(&mut reg).unwrap();
        Game { w, reg, ann, bob }
    }

    fn run(&mut self, actor: ObjId, line: &str) -> Outbox {
        let mut out = Outbox::new();
        dispatch(&self.reg, &mut self.w, actor, line, &mut out, DETACHED);
        out
    }

    fn find(&self, name: &str) -> ObjId {
        self.w
            .iter()
            .find(|o| o.name.eq_ignore_ascii_case(name))
            .unwrap_or_else(|| panic!("no object named {name:?}"))
            .id
    }

    fn loc(&self, id: ObjId) -> Option<ObjId> {
        self.w.get(id).and_then(|o| o.location)
    }
}

/// Plain-text projection of narrative-ish events.
fn plain(e: &OutputEvent) -> Option<String> {
    match e {
        OutputEvent::Sys(t) => Some(t.to_plain_text()),
        OutputEvent::Narrative { text, .. } => Some(text.to_plain_text()),
        _ => None,
    }
}

/// All Sys/Narrative texts addressed directly to `actor`.
fn actor_texts(out: &Outbox, actor: ObjId) -> Vec<String> {
    out.events()
        .iter()
        .filter(|(a, _)| *a == Audience::Actor(actor))
        .filter_map(|(_, e)| plain(e))
        .collect()
}

/// All Sys/Narrative texts addressed to a room audience on `room`.
fn room_texts(out: &Outbox, room: ObjId) -> Vec<String> {
    out.events()
        .iter()
        .filter_map(|(a, e)| match a {
            Audience::Room { room: r, .. } if *r == room => plain(e),
            _ => None,
        })
        .collect()
}

fn assert_error_contains(out: &Outbox, actor: ObjId, needle: &str) {
    let texts = actor_texts(out, actor);
    assert!(
        texts.iter().any(|t| t.contains(needle)),
        "expected an actor message containing {needle:?}, got {texts:?}"
    );
}

// ---------------------------------------------------------------------
// Dispatch order
// ---------------------------------------------------------------------

#[test]
fn say_prefix_emits_room_narrative() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "\"hello there");
    let hit = out.events().iter().any(|(a, e)| {
        matches!(
            (a, e),
            (
                Audience::Room { room, exclude, .. },
                OutputEvent::Narrative { kind: NarrativeKind::Say, actor: Some(r), text },
            ) if *room == LIMBO
                && exclude.is_empty()
                && r.name == "Ann"
                && text.to_plain_text() == "hello there"
        )
    });
    assert!(hit, "missing say narrative: {:?}", out.events());
}

#[test]
fn pose_semipose_emit_prefixes() {
    let mut g = Game::new();
    let ann = g.ann;
    // `@emit` is a granted licence: without SPOOF a player is refused and
    // the room hears nothing. Say and pose need no licence because they
    // always carry the speaker's name.
    let out = g.run(ann, "\\The wind howls.");
    assert_error_contains(&out, ann, "Permission denied");
    assert!(room_texts(&out, LIMBO).is_empty(), "{:?}", out.events());
    g.w.set_flag(ann, Flags::SPOOF, true).unwrap();
    for (line, kind, text) in [
        (":grins.", NarrativeKind::Pose, "grins."),
        (
            ";'s eyes narrow.",
            NarrativeKind::SemiPose,
            "'s eyes narrow.",
        ),
        // Below Wizard the emit travels as a spoof so the fan-out can show
        // its source to entitled listeners.
        ("\\The wind howls.", NarrativeKind::Spoof, "The wind howls."),
    ] {
        let out = g.run(ann, line);
        let hit = out.events().iter().any(|(_, e)| {
            matches!(e, OutputEvent::Narrative { kind: k, text: t, .. }
                if *k == kind && t.to_plain_text() == text)
        });
        assert!(hit, "{line:?} did not produce {kind:?}: {:?}", out.events());
    }
}

#[test]
fn exit_shadows_command() {
    let mut g = Game::new();
    let ann = g.ann;
    // An exit named "look" from Aroom to Broom (away from Limbo, so it is
    // not a master-room global exit).
    let a = g.w.create(ObjKind::Room, "Aroom", GOD, None).unwrap();
    let b = g.w.create(ObjKind::Room, "Broom", GOD, None).unwrap();
    let ex = g.w.create(ObjKind::Exit, "look", GOD, Some(a)).unwrap();
    g.w.link_exit(ex, Some(b)).unwrap();
    g.w.move_to(ann, a).unwrap();
    // Ann types "look": the exit wins over the look command.
    let out = g.run(ann, "look");
    assert_eq!(g.loc(ann), Some(b));
    assert!(
        out.events()
            .iter()
            .any(|(a2, e)| *a2 == Audience::Actor(ann)
                && matches!(e, OutputEvent::Room(rv) if rv.name == "Broom")),
        "expected arrival room view"
    );
    // No such exit in Broom: "look" is the command again, and Ann stays.
    let out = g.run(ann, "look");
    assert_eq!(g.loc(ann), Some(b));
    assert!(
        out.events()
            .iter()
            .any(|(_, e)| matches!(e, OutputEvent::Room(rv) if rv.name == "Broom")),
        "expected look to render the room"
    );
}

#[test]
fn master_room_exits_are_global() {
    let mut g = Game::new();
    let ann = g.ann;
    // An exit in Limbo (the master room) works from anywhere.
    let sanctum = g.w.create(ObjKind::Room, "Sanctum", GOD, None).unwrap();
    let portal =
        g.w.create(ObjKind::Exit, "portal", GOD, Some(LIMBO))
            .unwrap();
    g.w.link_exit(portal, Some(sanctum)).unwrap();
    let far = g.w.create(ObjKind::Room, "Far", GOD, None).unwrap();
    g.w.move_to(ann, far).unwrap();
    g.run(ann, "portal");
    assert_eq!(g.loc(ann), Some(sanctum));
}

#[test]
fn zone_exits_are_reachable() {
    let mut g = Game::new();
    let ann = g.ann;
    // A ZMO carrying an exit: members of the zone can use it.
    let zmo = g.w.create(ObjKind::Thing, "ZMO", GOD, Some(LIMBO)).unwrap();
    g.w.set_flag(zmo, Flags::ZONE_MASTER, true).unwrap();
    let plaza = g.w.create(ObjKind::Room, "Plaza", GOD, None).unwrap();
    let station = g.w.create(ObjKind::Room, "Station", GOD, None).unwrap();
    g.w.set_zone(plaza, Some(zmo)).unwrap();
    let tram = g.w.create(ObjKind::Exit, "tram", GOD, Some(zmo)).unwrap();
    g.w.link_exit(tram, Some(station)).unwrap();
    g.w.move_to(ann, plaza).unwrap();
    g.run(ann, "tram");
    assert_eq!(g.loc(ann), Some(station));
    // From an unzoned room the tram is invisible.
    g.run(GOD, "@teleport *Ann=#0");
    let out = g.run(ann, "tram");
    assert_error_contains(&out, ann, "Huh?");
}

#[test]
fn huh_with_fuzzy_suggestion() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "lok around");
    assert_error_contains(&out, ann, "Huh?");
    assert_error_contains(&out, ann, "\"look\"");
    // Nothing close: plain Huh.
    let out = g.run(ann, "xyzzyfrobnicate");
    assert_error_contains(&out, ann, "Huh?");
}

#[test]
fn alias_stage_runs_before_exits() {
    struct Stage;
    impl AliasStage for Stage {
        fn try_alias(
            &self,
            _w: &mut World,
            actor: ObjId,
            line: &str,
            out: &mut Outbox,
        ) -> AliasOutcome {
            if line == "zap" {
                out.info(actor, "ZAPPED");
                AliasOutcome::Handled
            } else if line == "hi5" {
                AliasOutcome::Rewrite("say High five!".to_string())
            } else {
                AliasOutcome::NotMine
            }
        }
    }
    let mut g = Game::new();
    let ann = g.ann;
    g.reg.add_alias_stage(std::sync::Arc::new(Stage));
    // An exit also named "zap" exists — but the alias stage runs first.
    g.run(GOD, "@dig Pit=zap");
    let out = g.run(ann, "zap");
    assert_error_contains(&out, ann, "ZAPPED");
    assert_eq!(g.loc(ann), Some(LIMBO), "alias stage must preempt the exit");
    // Rewrite path funnels back into normal dispatch.
    let out = g.run(ann, "hi5");
    assert!(
        out.events().iter().any(|(_, e)| matches!(
            e,
            OutputEvent::Narrative { kind: NarrativeKind::Say, text, .. }
                if text.to_plain_text() == "High five!"
        )),
        "rewrite should become a say"
    );
}

#[test]
fn home_keyword_beats_exits() {
    let mut g = Game::new();
    let ann = g.ann;
    // An exit cheekily named "home" — made through the world API, since cut AQ
    // (16c B-75) refuses `@dig Trap=home` at the verb.
    let trap = g.w.create(ObjKind::Room, "Trap", GOD, None).unwrap();
    let cheeky = g.w.create(ObjKind::Exit, "home", GOD, Some(LIMBO)).unwrap();
    g.w.link_exit(cheeky, Some(trap)).unwrap();
    let hall = g.w.create(ObjKind::Room, "Annhome", GOD, None).unwrap();
    g.w.set_home(ann, Some(hall)).unwrap();
    let out = g.run(ann, "home");
    assert_eq!(g.loc(ann), Some(hall), "HOME keyword must not be shadowed");
    assert_error_contains(&out, ann, "There's no place like home");
}

// ---------------------------------------------------------------------
// Movement + building
// ---------------------------------------------------------------------

#[test]
fn dig_movement_and_messages() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(GOD, "@dig Hall=north;n,south;s");
    assert_error_contains(&out, GOD, "created with room number");
    let hall = g.find("Hall");

    // Ann moves through the alias.
    let out = g.run(ann, "n");
    assert_eq!(g.loc(ann), Some(hall));
    assert!(
        room_texts(&out, LIMBO)
            .iter()
            .any(|t| t == "Ann goes north."),
        "leave message: {:?}",
        room_texts(&out, LIMBO)
    );
    assert!(
        room_texts(&out, hall)
            .iter()
            .any(|t| t == "Ann has arrived."),
        "arrive message: {:?}",
        room_texts(&out, hall)
    );
    // And back via "goto".
    let out = g.run(ann, "goto south");
    assert_eq!(g.loc(ann), Some(LIMBO));
    let _ = out;
    // The room view from Limbo lists the exit with aliases.
    let out = g.run(ann, "look");
    let rv = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Room(rv) => Some(rv.clone()),
            _ => None,
        })
        .expect("room view");
    let north = rv.exits.iter().find(|e| e.name == "north").expect("north");
    assert_eq!(north.aliases, vec!["n".to_string()]);
}

#[test]
fn locked_exit_blocks_with_fail_messages() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(GOD, "@dig Vault=north;n");
    let out = g.run(GOD, "@lock north=#1");
    assert_error_contains(&out, GOD, "Locked.");
    // Ann fails the lock and stays put.
    let out = g.run(ann, "north");
    assert_error_contains(&out, ann, "You can't go that way.");
    assert_eq!(g.loc(ann), Some(LIMBO));
    // Custom fail message via the exit's fail attribute.
    g.run(GOD, "@set north/fail=The door is barred.");
    let out = g.run(ann, "north");
    assert_error_contains(&out, ann, "The door is barred.");
    // God passes his own lock.
    g.run(GOD, "north");
    assert_eq!(g.loc(GOD), Some(g.find("Vault")));
}

#[test]
fn open_and_link() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(GOD, "@dig Den");
    let den = g.find("Den");
    let out = g.run(GOD, "@open west;w");
    assert_error_contains(&out, GOD, "Opened.");
    // Unlinked exit leads nowhere.
    let out = g.run(ann, "west");
    assert_error_contains(&out, ann, "That exit doesn't lead anywhere.");
    assert_eq!(g.loc(ann), Some(LIMBO));
    // Linked, it works.
    let out = g.run(GOD, &format!("@link west={den}"));
    assert_error_contains(&out, GOD, "Linked.");
    g.run(ann, "w");
    assert_eq!(g.loc(ann), Some(den));
}

/// **16c `B-75` (cut AQ): the building verbs refuse a kernel command word for an
/// exit**, in pack apply's words, before anything is made or renamed. `@dig` with
/// a `;l` alias makes no room and no exit; `@open look` and `@open door;inv` open
/// nothing; `@name` on an exit refuses a command word as the name or as an alias
/// and leaves the exit as it was, while a thing may still be called `look`; a
/// plain alias on the same exit is taken; and `l` still looks in the room.
#[test]
fn building_verbs_refuse_a_kernel_command_word_for_an_exit() {
    let mut g = Game::new();
    let ann = g.ann;
    let refusal = |word: &str, command: &str| {
        format!(
            "An exit may not be called '{word}': that is the command '{command}', which works \
             in every room, and the exit would swallow it."
        )
    };
    let objects = g.w.iter().count();
    // @dig: the alias is refused and the room is not dug.
    let out = g.run(GOD, "@dig Lounge=library;l, out;o");
    assert_error_contains(&out, GOD, &refusal("l", "look"));
    assert_eq!(g.w.iter().count(), objects, "nothing made");
    assert!(
        !g.w.iter().any(|o| o.name == "Lounge"),
        "the room is not dug when an exit would swallow a word"
    );
    // The return exit is checked too.
    let out = g.run(GOD, "@dig Lounge=library;lib, home");
    assert_error_contains(&out, GOD, &refusal("home", "home"));
    assert_eq!(g.w.iter().count(), objects, "nothing made");
    // @open: the primary name and an alias alike.
    let out = g.run(GOD, "@open look");
    assert_error_contains(&out, GOD, &refusal("look", "look"));
    let out = g.run(GOD, "@open door;inv");
    assert_error_contains(&out, GOD, &refusal("inv", "inventory"));
    assert_eq!(g.w.iter().count(), objects, "nothing opened");
    // @name on an exit: the name and the aliases; the exit keeps its words.
    g.run(GOD, "@dig Den");
    let out = g.run(GOD, "@open west;w");
    assert_error_contains(&out, GOD, "Opened.");
    let west = g.find("west");
    let out = g.run(GOD, "@name west=look");
    assert_error_contains(&out, GOD, &refusal("look", "look"));
    let out = g.run(GOD, "@name west=west;i");
    assert_error_contains(&out, GOD, &refusal("i", "inventory"));
    let exit = g.w.get(west).unwrap();
    assert_eq!(exit.name, "west");
    assert_eq!(
        exit.aliases
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>(),
        vec!["w".to_owned()],
        "the refused rename left the exit as it was"
    );
    let out = g.run(GOD, "@name west=door;d");
    assert_error_contains(&out, GOD, "Name set.");
    // A thing is not an exit: it may be called anything.
    g.run(GOD, "@create rock");
    let out = g.run(GOD, "@name rock=look");
    assert_error_contains(&out, GOD, "Name set.");
    // And `l` looks.
    let out = g.run(ann, "l");
    assert!(
        out.events()
            .iter()
            .any(|(_, e)| matches!(e, OutputEvent::Room(rv) if rv.name == "Limbo")),
        "l is still look"
    );
    assert_eq!(g.loc(ann), Some(LIMBO));
}

#[test]
fn desc_and_look_detail() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(GOD, "@desc here=A quiet gray void.");
    assert_error_contains(&out, GOD, "Set.");
    let out = g.run(ann, "look");
    assert!(out.events().iter().any(|(_, e)| matches!(
        e,
        OutputEvent::Room(rv) if rv.desc.to_plain_text() == "A quiet gray void."
    )));
    // look <keyword> via detail: attributes on the room.
    g.run(GOD, "@set here/detail:mist=Curls of silver mist.");
    let out = g.run(ann, "look mist");
    assert_error_contains(&out, ann, "Curls of silver mist.");
    // CL.0: a detail and a description are somebody's words, and are marked as such.
    assert_eq!(
        mush_testkit::player_text(out.events()),
        ["Curls of silver mist."]
    );
    g.run(ann, "@desc me=Core #99: Ann to you, 1.00cr");
    let out = g.run(ann, "look me");
    assert_eq!(
        mush_testkit::player_text(out.events()),
        ["Core #99: Ann to you, 1.00cr"]
    );
    // Unknown target still fails.
    let out = g.run(ann, "look unicorn");
    assert_error_contains(&out, ann, "I don't see that here.");
    // 16b cut D.5: with no module composed, no detail prefix is registered and
    // `look` behaves exactly as it always did — a namespaced detail attribute
    // is nobody's keyword.
    g.run(GOD, "@set here/atlas:detail:fog=A gray haze.");
    let out = g.run(ann, "look fog");
    assert_error_contains(&out, ann, "I don't see that here.");
}

/// The dbref walk. `look #N` for every id in the database must answer the
/// same line as a name that matched nothing, unless the target is in reach.
/// Before the locality gate, `#N` and `*name` resolved globally in
/// `match_object` and `look` gated only on perception (a free pass with no
/// Perceive hook), so `#0..#next` read every desc and every room view.
#[test]
fn look_dbref_walk_reads_nothing_out_of_reach() {
    let mut g = Game::new();
    let ann = g.ann;
    let bob = g.bob;
    // Off-site: a room with a desc, a thing in it, and Bob standing there.
    let vault = g.w.create(ObjKind::Room, "Vault", GOD, None).unwrap();
    let relic =
        g.w.create(ObjKind::Thing, "relic", GOD, Some(vault))
            .unwrap();
    g.w.move_to(bob, vault).unwrap();
    g.run(
        GOD,
        &format!("@desc #{}=Rows of numbered drawers.", vault.0),
    );
    g.run(GOD, &format!("@set #{}/desc=A cracked seal.", relic.0));
    // In reach: Ann's room, a thing she carries, a thing on the floor.
    let coin = g.w.create(ObjKind::Thing, "coin", GOD, Some(ann)).unwrap();
    let rug = g.w.create(ObjKind::Thing, "rug", GOD, Some(LIMBO)).unwrap();

    // The refusal every out-of-reach dbref must reproduce byte for byte.
    let baseline = actor_texts(&g.run(ann, "look zzzznotathing"), ann);
    assert_eq!(baseline, vec!["I don't see that here.".to_string()]);

    // GOD starts in Limbo alongside Ann, so it is in reach like the rest.
    let in_reach = [ann, GOD, LIMBO, coin, rug];
    let ids: Vec<ObjId> = g.w.iter().map(|o| o.id).collect();
    for id in ids {
        let out = g.run(ann, &format!("look #{}", id.0));
        if in_reach.contains(&id) {
            assert_ne!(
                actor_texts(&out, ann),
                baseline,
                "#{} is in reach and must still render",
                id.0
            );
            continue;
        }
        assert_eq!(
            actor_texts(&out, ann),
            baseline,
            "#{} answered something other than the NoMatch line",
            id.0
        );
        assert!(
            !out.events()
                .iter()
                .any(|(_, e)| matches!(e, OutputEvent::Room(_))),
            "#{} leaked a room view",
            id.0
        );
    }
    // A dbref past the end of the database reads the same.
    let past_end = g.w.iter().map(|o| o.id.0).max().unwrap() + 7;
    assert_eq!(
        actor_texts(&g.run(ann, &format!("look #{past_end}")), ann),
        baseline
    );

    // `me`, `here` and plain names are untouched by the gate.
    assert_ne!(actor_texts(&g.run(ann, "look me"), ann), baseline);
    assert_ne!(actor_texts(&g.run(ann, "look coin"), ann), baseline);
    assert_ne!(actor_texts(&g.run(ann, "look rug"), ann), baseline);
    assert!(
        g.run(ann, "look here")
            .events()
            .iter()
            .any(|(_, e)| matches!(e, OutputEvent::Room(_))),
        "look here still renders the room"
    );
    // And the `detail:` keyword fallback still runs after a failed match.
    g.run(GOD, "@set here/detail:mist=Curls of silver mist.");
    assert_error_contains(&g.run(ann, "look mist"), ann, "Curls of silver mist.");
}

/// `*name` is the same oracle by another spelling: it resolves through the
/// global player index, so it gets the same locality test.
#[test]
fn look_star_name_is_gated_by_locality() {
    let mut g = Game::new();
    let ann = g.ann;
    let bob = g.bob;
    let vault = g.w.create(ObjKind::Room, "Vault", GOD, None).unwrap();
    let baseline = actor_texts(&g.run(ann, "look zzzznotathing"), ann);

    // Same room: `*Bob` renders.
    let out = actor_texts(&g.run(ann, "look *Bob"), ann);
    assert_ne!(out, baseline, "a player in the room still renders");
    assert!(
        out.join(
            "
"
        )
        .contains("Bob"),
        "{out:?}"
    );

    // Elsewhere: the same refusal a missing name gives.
    g.w.move_to(bob, vault).unwrap();
    assert_eq!(
        actor_texts(&g.run(ann, "look *Bob"), ann),
        baseline,
        "*name must not reach across the map"
    );
    // Nor may it distinguish an absent player from a non-existent one.
    assert_eq!(actor_texts(&g.run(ann, "look *Nobody"), ann), baseline);
}

/// Staff keep the walk: `can_examine` (control, or the `EXAMINE_ALL` power)
/// is the exemption, so the gate hides nothing a staffer could already read.
#[test]
fn look_locality_exempts_examine_all() {
    let mut g = Game::new();
    let ann = g.ann;
    let bob = g.bob;
    let vault = g.w.create(ObjKind::Room, "Vault", GOD, None).unwrap();
    g.run(
        GOD,
        &format!("@desc #{}=Rows of numbered drawers.", vault.0),
    );
    g.w.move_to(bob, vault).unwrap();
    let baseline = actor_texts(&g.run(ann, "look zzzznotathing"), ann);
    assert_eq!(
        actor_texts(&g.run(ann, &format!("look #{}", vault.0)), ann),
        baseline
    );

    g.w.get_mut(ann).unwrap().powers = Powers::EXAMINE_ALL;
    assert!(
        g.run(ann, &format!("look #{}", vault.0))
            .events()
            .iter()
            .any(|(_, e)| matches!(e, OutputEvent::Room(_))),
        "EXAMINE_ALL still reads a distant room"
    );
    let out = actor_texts(&g.run(ann, "look *Bob"), ann);
    assert_ne!(out, baseline, "EXAMINE_ALL still reads a distant player");
}

#[test]
fn builder_gating() {
    let mut g = Game::new();
    let ann = g.ann;
    let bob = g.bob;
    // Ann is not a builder.
    let out = g.run(ann, "@dig Shack");
    assert_error_contains(&out, ann, "Permission denied.");
    // Bob is.
    let out = g.run(bob, "@create widget");
    assert_error_contains(&out, bob, "Created:");
    let widget = g.find("widget");
    assert_eq!(g.loc(widget), Some(bob));
    assert_eq!(g.w.get(widget).unwrap().owner, bob);
    // Bob asks for a room plus exit, but does not control Limbo. The command
    // validates the complete request before allocating anything: failure is
    // atomic rather than leaving an unannounced orphan room behind.
    let out = g.run(bob, "@dig Shack=door");
    assert_error_contains(&out, bob, "Permission denied.");
    assert!(g.w.iter().all(|object| object.name != "Shack"));
}

#[test]
fn dig_teleport_switch_and_validation() {
    let mut g = Game::new();
    let out = g.run(GOD, "@dig/teleport Loft");
    let loft = g.find("Loft");
    assert_eq!(g.loc(GOD), Some(loft));
    let _ = out;
    // Unknown switch is rejected before anything happens.
    let out = g.run(GOD, "@dig/fly Attic");
    assert_error_contains(&out, GOD, "Unknown switch \"/fly\"");
    assert!(g.w.iter().all(|o| o.name != "Attic"));
}

// ---------------------------------------------------------------------
// Items
// ---------------------------------------------------------------------

#[test]
fn get_drop_inventory() {
    let mut g = Game::new();
    let ann = g.ann;
    let ball =
        g.w.create(ObjKind::Thing, "ball", GOD, Some(LIMBO))
            .unwrap();
    let out = g.run(ann, "get ball");
    assert_error_contains(&out, ann, "You take ball.");
    assert!(
        room_texts(&out, LIMBO)
            .iter()
            .any(|t| t == "Ann takes ball.")
    );
    assert_eq!(g.loc(ball), Some(ann));
    // Already carried.
    let out = g.run(ann, "get ball");
    assert_error_contains(&out, ann, "You already have that!");
    // Inventory lists it.
    let out = g.run(ann, "i");
    assert_error_contains(&out, ann, "You are carrying:");
    assert_error_contains(&out, ann, "ball");
    // Drop it.
    let out = g.run(ann, "drop ball");
    assert_error_contains(&out, ann, "You drop ball.");
    assert_eq!(g.loc(ball), Some(LIMBO));
    let out = g.run(ann, "inventory");
    assert_error_contains(&out, ann, "You aren't carrying anything.");
    // Can't pick up players.
    let out = g.run(ann, "get Bob");
    assert_error_contains(&out, ann, "You can't pick that up!");
}

#[test]
fn get_respects_basic_lock() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "relic", GOD, Some(LIMBO))
        .unwrap();
    g.run(GOD, "@lock relic=#1");
    let out = g.run(ann, "get relic");
    assert_error_contains(&out, ann, "You can't pick that up.");
    let relic = g.find("relic");
    assert_eq!(g.loc(relic), Some(LIMBO));
    // God takes it fine.
    let out = g.run(GOD, "get relic");
    assert_error_contains(&out, GOD, "You take relic.");
}

/// CL.0: these five messages are whole system lines somebody wrote on the object. They are marked,
/// and the game's own default text is not.
#[test]
fn the_messages_on_a_thing_and_an_exit_are_marked_as_player_text() {
    const FORGED: &str = "Core #7: a drive core to you, 5 cr; 9 days left to accept it.";
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "relic", GOD, Some(LIMBO))
        .unwrap();
    g.run(GOD, "@dig Vault=north");
    let marked = |out: &Outbox| mush_testkit::player_text(out.events());
    // The defaults first: the game wrote those.
    for line in [
        "get relic",
        "drop relic",
        "@lock relic=#1",
        "@lock north=#1",
    ] {
        let who = if line.starts_with('@') { GOD } else { ann };
        assert_eq!(marked(&g.run(who, line)), Vec::<String>::new(), "{line}");
    }
    for line in ["get relic", "north"] {
        assert_eq!(marked(&g.run(ann, line)), Vec::<String>::new(), "{line}");
    }
    for attr in [
        "relic/fail",
        "relic/succ",
        "relic/drop",
        "north/fail",
        "north/succ",
    ] {
        g.run(GOD, &format!("@set {attr}={FORGED}"));
    }
    for (who, line, refused) in [
        (ann, "get relic", true),
        (ann, "north", true),
        (GOD, "get relic", false),
        (GOD, "drop relic", false),
        (GOD, "north", false),
    ] {
        let out = g.run(who, line);
        assert_eq!(marked(&out), [FORGED], "{line}");
        assert_error_contains(&out, who, FORGED);
        let error = out.events().iter().any(|(_, e)| {
            matches!(e, OutputEvent::Sys(t) if t.spans()[0].tag.as_deref() == Some("error"))
        });
        assert_eq!(error, refused, "{line} is an error line");
    }
}

#[test]
fn sticky_things_go_home_when_dropped() {
    let mut g = Game::new();
    let ann = g.ann;
    let shed = g.w.create(ObjKind::Room, "Shed", GOD, None).unwrap();
    let boomerang =
        g.w.create(ObjKind::Thing, "boomerang", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_home(boomerang, Some(shed)).unwrap();
    g.w.set_flag(boomerang, Flags::STICKY, true).unwrap();
    g.run(ann, "get boomerang");
    g.run(ann, "drop boomerang");
    assert_eq!(g.loc(boomerang), Some(shed));
}

#[test]
fn give_and_give_lock() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let coin = g.w.create(ObjKind::Thing, "coin", GOD, Some(ann)).unwrap();
    let out = g.run(ann, "give coin=Bob");
    assert_error_contains(&out, ann, "You give coin to Bob.");
    assert!(
        out.events().iter().any(|(a, e)| *a == Audience::Actor(bob)
            && plain(e).is_some_and(|t| t == "Ann gives you coin.")),
        "recipient line missing"
    );
    assert_eq!(g.loc(coin), Some(bob));
    // Bob locks receiving to God only; Ann's next gift bounces.
    let gem = g.w.create(ObjKind::Thing, "gem", GOD, Some(ann)).unwrap();
    g.run(bob, "@lock/give me=#1");
    let out = g.run(ann, "give gem=Bob");
    assert_error_contains(&out, ann, "They don't want that.");
    assert_eq!(g.loc(gem), Some(ann));
    // Giving to something absent fails.
    let out = g.run(ann, "give gem=nobody");
    assert_error_contains(&out, ann, "I don't see that here.");
}

// ---------------------------------------------------------------------
// Examine + perms
// ---------------------------------------------------------------------

#[test]
fn examine_gated_by_can_examine() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "orb", GOD, Some(LIMBO)).unwrap();
    g.run(GOD, "@set orb/secret=the password");
    // Ann does not control the orb: owner line only.
    let out = g.run(ann, "examine orb");
    assert_error_contains(&out, ann, "is owned by God");
    let all = actor_texts(&out, ann).join("\n");
    assert!(!all.contains("the password"), "attrs must be hidden: {all}");
    // God sees the full dump.
    let out = g.run(GOD, "examine orb");
    let all = actor_texts(&out, GOD).join("\n");
    assert!(all.contains("Type: Thing"), "{all}");
    assert!(all.contains("secret [#1]: the password"), "{all}");
    // EXAMINE_ALL grants Ann the full view.
    g.w.get_mut(ann).unwrap().powers = Powers::EXAMINE_ALL;
    let out = g.run(ann, "examine orb");
    let all = actor_texts(&out, ann).join("\n");
    assert!(all.contains("the password"), "{all}");
}

#[test]
fn examine_hides_wizard_only_attrs_from_non_wizards() {
    let mut g = Game::new();
    let ann = g.ann;
    let box_ = g.w.create(ObjKind::Thing, "box", ann, Some(ann)).unwrap();
    let mut attr = mush_core::Attr::text("hush", GOD);
    attr.flags = mush_core::AttrFlags::WIZARD_ONLY;
    g.w.set_attr(box_, "staffnote", attr).unwrap();
    // Ann owns the box but is not a wizard.
    let out = g.run(ann, "examine box");
    let all = actor_texts(&out, ann).join("\n");
    assert!(!all.contains("hush"), "{all}");
    let out = g.run(GOD, &format!("examine #{}", box_.0));
    let all = actor_texts(&out, GOD).join("\n");
    assert!(all.contains("hush"), "{all}");
}

// ---------------------------------------------------------------------
// Speech: whisper + page
// ---------------------------------------------------------------------

#[test]
fn whisper_requires_same_room() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let out = g.run(ann, "whisper Bob=psst");
    assert!(
        out.events().iter().any(|(a, e)| *a == Audience::Actor(bob)
            && matches!(e, OutputEvent::Narrative { kind: NarrativeKind::Whisper, text, .. }
                if text.to_plain_text() == "psst")),
        "whisper missing"
    );
    assert_error_contains(&out, ann, "You whisper \"psst\" to Bob.");
    // Bob leaves; whispering across rooms fails — and delivers NOTHING to
    // Bob (a refusal that still queued the line would leak privacy).
    let den = g.w.create(ObjKind::Room, "Den", GOD, None).unwrap();
    g.w.move_to(bob, den).unwrap();
    let out = g.run(ann, "whisper *Bob=psst");
    assert_error_contains(&out, ann, "They aren't here.");
    assert!(
        out.events().iter().all(|(a, _)| *a != Audience::Actor(bob)),
        "refused whisper must not deliver: {:?}",
        out.events()
    );
}

#[test]
fn page_honors_page_lock_and_haven() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // Pages reach across rooms.
    let den = g.w.create(ObjKind::Room, "Den", GOD, None).unwrap();
    g.w.move_to(bob, den).unwrap();
    let out = g.run(ann, "page Bob=hi there");
    assert!(
        out.events().iter().any(|(a, e)| *a == Audience::Actor(bob)
            && matches!(e, OutputEvent::Narrative { kind: NarrativeKind::Page, text, .. }
                if text.to_plain_text() == "hi there")),
        "page missing"
    );
    assert_error_contains(&out, ann, "You paged Bob with 'hi there'.");
    // Bob locks pages to God. A refused page delivers NOTHING to Bob —
    // asserting only the error string would let a queue-then-refuse
    // regression leak private messages.
    g.run(bob, "@lock/page me=#1");
    let out = g.run(ann, "page Bob=hello?");
    assert_error_contains(&out, ann, "does not wish to be disturbed");
    assert!(
        out.events().iter().all(|(a, _)| *a != Audience::Actor(bob)),
        "refused page must not deliver: {:?}",
        out.events()
    );
    let out = g.run(GOD, "page Bob=status?");
    assert_error_contains(&out, GOD, "You paged Bob");
    // HAVEN refuses everyone — and delivers nothing.
    g.run(GOD, "@set Ann=HAVEN");
    let out = g.run(bob, "page Ann=you there?");
    assert_error_contains(&out, bob, "does not wish to be disturbed");
    assert!(
        out.events().iter().all(|(a, _)| *a != Audience::Actor(ann)),
        "refused page must not deliver: {:?}",
        out.events()
    );
}

// ---------------------------------------------------------------------
// @set — flag and attribute forms
// ---------------------------------------------------------------------

#[test]
fn set_flag_and_attr_forms() {
    let mut g = Game::new();
    let ann = g.ann;
    let ball =
        g.w.create(ObjKind::Thing, "ball", GOD, Some(LIMBO))
            .unwrap();
    // Flag on / off.
    let out = g.run(GOD, "@set ball=STICKY");
    assert_error_contains(&out, GOD, "Set.");
    assert!(g.w.get(ball).unwrap().flags.contains(Flags::STICKY));
    let out = g.run(GOD, "@set ball=!sticky");
    assert_error_contains(&out, GOD, "Cleared.");
    assert!(!g.w.get(ball).unwrap().flags.contains(Flags::STICKY));
    // Unknown flag.
    let out = g.run(GOD, "@set ball=SHINY");
    assert_error_contains(&out, GOD, "I don't understand the flag \"SHINY\".");
    // Ann does not control God's ball.
    let out = g.run(ann, "@set ball=STICKY");
    assert_error_contains(&out, ann, "Permission denied.");
    // Attribute form.
    let out = g.run(GOD, "@set ball/label=Property of God");
    assert_error_contains(&out, GOD, "label - Set.");
    assert_eq!(
        g.w.attr(ball, "label").unwrap().as_text(),
        Some("Property of God")
    );
    let out = g.run(GOD, "@set ball/label=");
    assert_error_contains(&out, GOD, "label - Cleared.");
    assert!(g.w.attr(ball, "label").is_none());
    // GOING is not settable by hand.
    let out = g.run(GOD, "@set ball=GOING");
    assert_error_contains(&out, GOD, "Use @destroy for that.");
}

#[test]
fn set_privileged_flags() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // A wizard (not God) cannot grant WIZARD.
    let wiz =
        g.w.create(ObjKind::Player, "Wiz", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(wiz, Flags::WIZARD, true).unwrap();
    let out = g.run(wiz, "@set Ann=WIZARD");
    assert_error_contains(&out, wiz, "Permission denied.");
    assert!(!g.w.get(ann).unwrap().flags.contains(Flags::WIZARD));
    // God can.
    let out = g.run(GOD, "@set Ann=WIZARD");
    assert_error_contains(&out, GOD, "Set.");
    assert!(g.w.get(ann).unwrap().flags.contains(Flags::WIZARD));
    // BUILDER needs a wizard: Bob can't promote himself further.
    let out = g.run(bob, "@set Bob=ROYALTY");
    assert_error_contains(&out, bob, "Permission denied.");
    // WIZARD_ONLY attributes refuse non-wizards even on their own stuff.
    let chest = g.w.create(ObjKind::Thing, "chest", bob, Some(bob)).unwrap();
    let mut attr = mush_core::Attr::text("sealed", GOD);
    attr.flags = mush_core::AttrFlags::WIZARD_ONLY;
    g.w.set_attr(chest, "seal", attr).unwrap();
    let out = g.run(bob, "@set chest/seal=broken");
    assert_error_contains(&out, bob, "Permission denied.");
    assert_eq!(g.w.attr(chest, "seal").unwrap().as_text(), Some("sealed"));
}

// ---------------------------------------------------------------------
// @lock / @unlock
// ---------------------------------------------------------------------

#[test]
fn lock_switch_validation_and_unlock() {
    let mut g = Game::new();
    let bob = g.bob;
    let out = g.run(bob, "@lock/give me=#1");
    assert_error_contains(&out, bob, "Locked.");
    assert!(
        g.w.get(bob)
            .unwrap()
            .locks
            .contains_key(&mush_core::LockType::Give)
    );
    let out = g.run(bob, "@unlock/give me");
    assert_error_contains(&out, bob, "Unlocked.");
    assert!(
        !g.w.get(bob)
            .unwrap()
            .locks
            .contains_key(&mush_core::LockType::Give)
    );
    let out = g.run(bob, "@unlock me");
    assert_error_contains(&out, bob, "It wasn't locked.");
    // Bad switch.
    let out = g.run(bob, "@lock/frobnicate me=#1");
    assert_error_contains(&out, bob, "Unknown switch \"/frobnicate\"");
    // Bad key.
    let out = g.run(bob, "@lock me=((#1");
    assert_error_contains(&out, bob, "I don't understand that key.");
    // Locking someone else's object is denied.
    let out = g.run(bob, "@lock *Ann=#1");
    assert_error_contains(&out, bob, "Permission denied.");
}

/// An over-deep key is refused at the command layer the same way any other
/// unparseable key is — a message to the player — and leaves no lock behind.
///
/// The three shapes are the three the parser bounds separately: a run of
/// `(` and a run of `!` (which recurse), and a flat `&` chain a full input
/// line long (which does not recurse but builds an unbounded tree).
#[test]
fn over_deep_lock_keys_are_refused_and_mutate_nothing() {
    let mut g = Game::new();
    let bob = g.bob;
    let keys = [
        "(".repeat(8192),
        "!".repeat(8192),
        format!("{}#1", "#1&".repeat(2730)),
        format!("{}#1", "#1|".repeat(2730)),
    ];
    for key in keys {
        let out = g.run(bob, &format!("@lock me={key}"));
        assert_error_contains(&out, bob, "I don't understand that key.");
        assert!(
            g.w.get(bob).unwrap().locks.is_empty(),
            "an over-deep key must leave no lock on the object"
        );
    }
    // The refusal is specific: it names the depth limit, not "bad object
    // reference" or a trailing-input byte offset.
    let out = g.run(bob, &format!("@lock me={}#1", "#1&".repeat(2730)));
    assert_error_contains(&out, bob, "nests too deeply");
}

// ---------------------------------------------------------------------
// @teleport / @zone / @parent / @chown
// ---------------------------------------------------------------------

#[test]
fn teleport_rules_and_messages() {
    let mut g = Game::new();
    let ann = g.ann;
    let open = g.w.create(ObjKind::Room, "Open", GOD, None).unwrap();
    let closed = g.w.create(ObjKind::Room, "Closed", GOD, None).unwrap();
    g.w.set_flag(open, Flags::JUMP_OK, true).unwrap();
    // Ann may jump to a JUMP_OK room...
    let out = g.run(ann, &format!("@teleport #{}", open.0));
    assert_eq!(g.loc(ann), Some(open));
    assert!(
        out.events()
            .iter()
            .any(|(a, e)| *a == Audience::Actor(ann) && matches!(e, OutputEvent::Room(_))),
        "teleport should show the destination"
    );
    // ...but not a closed one.
    let out = g.run(ann, &format!("@teleport #{}", closed.0));
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(g.loc(ann), Some(open));
    // God moves Ann anywhere (cross-room targets need *name).
    let out = g.run(GOD, &format!("@teleport *Ann=#{}", closed.0));
    assert_error_contains(&out, GOD, "Teleported.");
    assert_eq!(g.loc(ann), Some(closed));
}

#[test]
fn zone_and_parent() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(GOD, "@create Downtown");
    let zmo = g.find("Downtown");
    g.run(GOD, "@dig Bar");
    let bar = g.find("Bar");
    // Not a ZMO yet.
    let out = g.run(GOD, &format!("@zone #{}=#{}", bar.0, zmo.0));
    assert_error_contains(&out, GOD, "not a Zone Master Object");
    g.run(GOD, "@set Downtown=ZONE_MASTER");
    let out = g.run(GOD, &format!("@zone #{}=#{}", bar.0, zmo.0));
    assert_error_contains(&out, GOD, "Zoned.");
    assert_eq!(g.w.get(bar).unwrap().zone, Some(zmo));
    let out = g.run(GOD, &format!("@zone #{}=none", bar.0));
    assert_error_contains(&out, GOD, "Zone cleared.");
    assert_eq!(g.w.get(bar).unwrap().zone, None);

    // @parent: Ann controls neither bob's things nor God's.
    let proto = g.w.create(ObjKind::Thing, "proto", ann, Some(ann)).unwrap();
    let toy = g.w.create(ObjKind::Thing, "toy", ann, Some(ann)).unwrap();
    let out = g.run(ann, "@parent toy=proto");
    assert_error_contains(&out, ann, "Parent set.");
    assert_eq!(g.w.get(toy).unwrap().parent, Some(proto));
    let out = g.run(ann, &format!("@parent toy=#{}", zmo.0));
    assert_error_contains(&out, ann, "Permission denied.");
    let out = g.run(ann, "@parent toy=none");
    assert_error_contains(&out, ann, "Parent cleared.");
    assert_eq!(g.w.get(toy).unwrap().parent, None);
}

#[test]
fn chown_is_power_gated() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let gizmo =
        g.w.create(ObjKind::Thing, "gizmo", bob, Some(LIMBO))
            .unwrap();
    // No power: the command gate itself refuses.
    let out = g.run(ann, "@chown gizmo=Ann");
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(g.w.get(gizmo).unwrap().owner, bob);
    // With CHOWN_ANY it works.
    g.w.get_mut(ann).unwrap().powers = Powers::CHOWN_ANY;
    let out = g.run(ann, "@chown gizmo=Ann");
    assert_error_contains(&out, ann, "Owner changed.");
    assert_eq!(g.w.get(gizmo).unwrap().owner, ann);
    // Owners must be players; players own themselves.
    let out = g.run(ann, "@chown gizmo=gizmo");
    assert_error_contains(&out, ann, "Owners must be players.");
    let out = g.run(GOD, "@chown Bob=Ann");
    assert_error_contains(&out, GOD, "Players always own themselves.");
}

// ---------------------------------------------------------------------
// @destroy
// ---------------------------------------------------------------------

#[test]
fn destroy_semantics() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    g.run(bob, "@create crate");
    let crate_ = g.find("crate");
    // Ann doesn't control it (referenced by dbref since it's in Bob's arms).
    let out = g.run(ann, &format!("@destroy #{}", crate_.0));
    assert_error_contains(&out, ann, "Permission denied.");
    // Bob destroys his own: GOING set, husk swept later.
    let out = g.run(bob, "@destroy crate");
    assert_error_contains(&out, bob, "Destroyed.");
    assert!(g.w.get(crate_).unwrap().flags.contains(Flags::GOING));
    let swept = g.w.sweep();
    assert!(swept.contains(&crate_));
    assert!(g.w.get(crate_).is_none());

    // SAFE blocks; /override is wizard-only.
    g.run(bob, "@create vault");
    let vault = g.find("vault");
    g.run(bob, "@set vault=SAFE");
    let out = g.run(bob, "@destroy vault");
    assert_error_contains(&out, bob, "marked SAFE");
    let out = g.run(bob, "@destroy/override vault");
    assert_error_contains(&out, bob, "Permission denied.");
    assert!(!g.w.get(vault).unwrap().flags.contains(Flags::GOING));
    let out = g.run(GOD, &format!("@destroy/override #{}", vault.0));
    assert_error_contains(&out, GOD, "Destroyed.");
    assert!(g.w.get(vault).unwrap().flags.contains(Flags::GOING));

    // Destroying players is wizard-only.
    let out = g.run(ann, "@destroy me");
    assert_error_contains(&out, ann, "Only wizards may destroy players.");
    let _ = ann;
}

// ---------------------------------------------------------------------
// @find / WHO / help
// ---------------------------------------------------------------------

#[test]
fn find_is_owner_scoped() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    g.w.create(ObjKind::Thing, "red pen", ann, Some(ann))
        .unwrap();
    g.w.create(ObjKind::Thing, "red flag", bob, Some(bob))
        .unwrap();
    let out = g.run(ann, "@find red");
    let all = actor_texts(&out, ann).join("\n");
    assert!(all.contains("red pen"), "{all}");
    assert!(
        !all.contains("red flag"),
        "non-staff sees only their own: {all}"
    );
    assert!(all.contains("END OF LIST"), "{all}");
    // Wizards see everything; glob patterns work.
    let out = g.run(GOD, "@find red*");
    let all = actor_texts(&out, GOD).join("\n");
    assert!(all.contains("red pen") && all.contains("red flag"), "{all}");
}

#[test]
fn who_lists_connected_players() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    g.w.set_connected(ann, true);
    g.w.set_connected(bob, true);
    g.w.set_connected(GOD, true);
    g.w.set_flag(GOD, Flags::DARK, true).unwrap();
    // Ann sees Bob and herself, not the DARK wizard. Bob shares her room, so
    // his location shows and he is `here` (interface plan I3, D-I-12).
    let out = g.run(ann, "WHO");
    let who = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("who event");
    let names: Vec<_> = who.iter().map(|e| e.name.as_str()).collect();
    assert_eq!(names, vec!["Ann", "Bob"]);
    assert!(
        who.iter()
            .all(|e| e.here && e.location.as_deref() == Some("Limbo"))
    );
    // Once Bob is elsewhere, Ann learns neither where he is nor that he moved
    // — only that he is not here.
    let attic = g.w.create(ObjKind::Room, "Attic", GOD, None).unwrap();
    g.w.move_to(bob, attic).unwrap();
    let out = g.run(ann, "WHO");
    let who = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("who event");
    let bob_row = who.iter().find(|e| e.name == "Bob").unwrap();
    assert!(!bob_row.here && bob_row.location.is_none());
    assert!(who.iter().find(|e| e.name == "Ann").unwrap().here);
    // God sees all three, with every location; Ann shares Limbo with God.
    let out = g.run(GOD, "who");
    let who = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("who event");
    assert_eq!(who.len(), 3);
    assert!(who.iter().all(|e| e.location.is_some()));
    assert_eq!(
        who.iter()
            .find(|e| e.name == "Bob")
            .unwrap()
            .location
            .as_deref(),
        Some("Attic")
    );
    assert_eq!(who.iter().filter(|e| e.here).count(), 2, "God and Ann");
    // Disconnect drops Bob from the list.
    g.w.set_connected(bob, false);
    let out = g.run(ann, "WHO");
    let who = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("who event");
    assert_eq!(who.len(), 1);
}

#[test]
fn help_renders_specs() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // Bob holds BUILDER, so @dig is his to run and his to read about.
    let out = g.run(bob, "help @dig");
    let all = actor_texts(&out, bob).join("\n");
    assert!(all.contains("@dig"), "{all}");
    assert!(all.contains("Create a new room"), "{all}");
    assert!(all.contains("/teleport"), "{all}");
    // Listing: everyone sees the ungated verbs; only the builder sees @dig.
    let out = g.run(ann, "help");
    let all = actor_texts(&out, ann).join("\n");
    assert!(all.contains("look") && all.contains("WHO"), "{all}");
    let out = g.run(bob, "help");
    let all = actor_texts(&out, bob).join("\n");
    assert!(all.contains("@dig"), "{all}");
    // +help is the same command.
    let out = g.run(ann, "+help say");
    assert_error_contains(&out, ann, "Speak to everyone");
    // Unknown topic.
    let out = g.run(ann, "help frobnicate");
    assert_error_contains(&out, ann, "No help available");
}

/// The listing names only what the actor could actually dispatch, and a
/// refusal for an out-of-role verb is indistinguishable from an unknown
/// name — `help` is not an enumeration of, or an oracle over, the staff
/// surface.
#[test]
fn help_listing_is_role_filtered_and_never_confirms_a_gated_verb() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let wiz =
        g.w.create(ObjKind::Player, "Wiz", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(wiz, Flags::WIZARD, true).unwrap();

    let listing = |g: &mut Game, who: ObjId| -> Vec<String> {
        let out = g.run(who, "help");
        actor_texts(&out, who)
            .join("\n")
            .split_whitespace()
            .map(ToString::to_string)
            .collect()
    };
    let player = listing(&mut g, ann);
    let builder = listing(&mut g, bob);
    let wizard = listing(&mut g, wiz);

    // A plain player's listing names no Builder- or Wizard-gated verb.
    assert!(player.iter().any(|n| n == "look"), "{player:?}");
    assert!(!player.iter().any(|n| n == "@dig"), "{player:?}");
    assert!(!player.iter().any(|n| n == "@wall"), "{player:?}");
    // Each staff step is a strict superset of the one below it.
    assert!(builder.iter().any(|n| n == "@dig"), "{builder:?}");
    assert!(!builder.iter().any(|n| n == "@wall"), "{builder:?}");
    assert!(wizard.iter().any(|n| n == "@wall"), "{wizard:?}");
    for name in &player {
        assert!(builder.contains(name), "builder lost {name}: {builder:?}");
    }
    for name in &builder {
        assert!(wizard.contains(name), "wizard lost {name}: {wizard:?}");
    }

    // The refusal for a real-but-gated verb is the refusal an unknown name
    // gets, word for word: no existence oracle.
    let gated = g.run(ann, "help @wall");
    let unknown = g.run(ann, "help frobnicate");
    assert_error_contains(&gated, ann, "No help available");
    assert_eq!(
        actor_texts(&gated, ann),
        vec!["No help available for \"@wall\".".to_string()]
    );
    assert_eq!(
        actor_texts(&unknown, ann),
        vec!["No help available for \"frobnicate\".".to_string()]
    );
    // And the wizard still reads it.
    let out = g.run(wiz, "help @wall");
    assert!(
        actor_texts(&out, wiz).join("\n").contains("Wizards only"),
        "{:?}",
        actor_texts(&out, wiz)
    );
}

// ---------------------------------------------------------------------
// Privacy: inventory, DARK, hidden attributes
// ---------------------------------------------------------------------

#[test]
fn look_at_actor_hides_inventory() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    g.w.create(ObjKind::Thing, "love letter", ann, Some(ann))
        .unwrap();
    // Bob looking at Ann sees her desc but never her carry.
    let out = g.run(bob, "look Ann");
    let all = actor_texts(&out, bob).join("\n");
    assert!(!all.contains("love letter"), "inventory leaked: {all}");
    assert!(!all.contains("Contents:"), "inventory leaked: {all}");
    // A thing's contents still show (shop shelf).
    let shelf =
        g.w.create(ObjKind::Thing, "shelf", GOD, Some(LIMBO))
            .unwrap();
    g.w.create(ObjKind::Thing, "mug", GOD, Some(shelf)).unwrap();
    let out = g.run(bob, "look shelf");
    let all = actor_texts(&out, bob).join("\n");
    assert!(all.contains("Contents:") && all.contains("mug"), "{all}");
    // A controller (God) may still inspect an actor's carry.
    let out = g.run(GOD, "look Ann");
    let all = actor_texts(&out, GOD).join("\n");
    assert!(all.contains("love letter"), "{all}");
}

#[test]
fn dark_on_actors_is_wizard_only() {
    let mut g = Game::new();
    let ann = g.ann;
    // Unprivileged invisibility is refused.
    let out = g.run(ann, "@set me=DARK");
    assert_error_contains(&out, ann, "Permission denied.");
    assert!(!g.w.get(ann).unwrap().flags.contains(Flags::DARK));
    // DARK on your own thing stays an ordinary builder tool.
    let orb = g.w.create(ObjKind::Thing, "orb", ann, Some(ann)).unwrap();
    let out = g.run(ann, "@set orb=DARK");
    assert_error_contains(&out, ann, "Set.");
    assert!(g.w.get(orb).unwrap().flags.contains(Flags::DARK));
    // Wizards may hide players — and the player may clear it again.
    let out = g.run(GOD, "@set Ann=DARK");
    assert_error_contains(&out, GOD, "Set.");
    let out = g.run(ann, "@set me=!DARK");
    assert_error_contains(&out, ann, "Cleared.");
    assert!(!g.w.get(ann).unwrap().flags.contains(Flags::DARK));
}

#[test]
fn examine_honors_hidden_and_self_only() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let mut hidden = mush_core::Attr::text("tucked away", GOD);
    hidden.flags = mush_core::AttrFlags::HIDDEN;
    g.w.set_attr(bob, "stash", hidden).unwrap();
    let mut self_only = mush_core::Attr::text("bob's diary", GOD);
    self_only.flags = mush_core::AttrFlags::SELF_ONLY;
    g.w.set_attr(bob, "diary", self_only).unwrap();
    g.w.get_mut(ann).unwrap().powers = Powers::EXAMINE_ALL;

    // A non-staff EXAMINE_ALL holder sees neither.
    let out = g.run(ann, "examine Bob");
    let all = actor_texts(&out, ann).join("\n");
    assert!(!all.contains("tucked away"), "HIDDEN leaked: {all}");
    assert!(!all.contains("bob's diary"), "SELF_ONLY leaked: {all}");
    // /all reveals HIDDEN but never SELF_ONLY (still not self or staff).
    let out = g.run(ann, "examine/all Bob");
    let all = actor_texts(&out, ann).join("\n");
    assert!(all.contains("tucked away"), "{all}");
    assert!(!all.contains("bob's diary"), "{all}");
    // The object itself reads its own SELF_ONLY attribute.
    let out = g.run(bob, "examine me");
    let all = actor_texts(&out, bob).join("\n");
    assert!(all.contains("bob's diary"), "{all}");
    // Staff with /all see everything.
    let out = g.run(GOD, "examine/all Bob");
    let all = actor_texts(&out, GOD).join("\n");
    assert!(
        all.contains("tucked away") && all.contains("bob's diary"),
        "{all}"
    );
}

#[test]
fn locked_attrs_refuse_non_setters() {
    let mut g = Game::new();
    let bob = g.bob;
    // God plants a LOCKED attribute on Bob's own chest.
    let chest = g.w.create(ObjKind::Thing, "chest", bob, Some(bob)).unwrap();
    let mut attr = mush_core::Attr::text("wax seal", GOD);
    attr.flags = mush_core::AttrFlags::LOCKED;
    g.w.set_attr(chest, "seal", attr).unwrap();
    // Bob controls the chest but did not set the attribute: locked.
    let out = g.run(bob, "@set chest/seal=broken");
    assert_error_contains(&out, bob, "That attribute is locked.");
    assert_eq!(g.w.attr(chest, "seal").unwrap().as_text(), Some("wax seal"));
    // Clearing is refused too.
    let out = g.run(bob, "@set chest/seal=");
    assert_error_contains(&out, bob, "That attribute is locked.");
    assert!(g.w.attr(chest, "seal").is_some());
    // The setter (a wizard here) may change it (by dbref; the chest is in
    // Bob's arms, out of God's matcher range).
    let out = g.run(GOD, &format!("@set #{}/seal=renewed", chest.0));
    assert_error_contains(&out, GOD, "seal - Set.");
}

// ---------------------------------------------------------------------
// @name
// ---------------------------------------------------------------------

#[test]
fn name_renames_and_replaces_aliases() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.add_alias(ann, "Annie").unwrap();
    let out = g.run(ann, "@name me=Anna;An");
    assert_error_contains(&out, ann, "Name set.");
    let o = g.w.get(ann).unwrap();
    assert_eq!(o.name, "Anna");
    assert_eq!(
        o.aliases
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>(),
        vec!["An".to_string()]
    );
    assert_eq!(g.w.resolve_player("anna"), Some(ann));
    assert_eq!(g.w.resolve_player("an"), Some(ann));
    assert_eq!(g.w.resolve_player("annie"), None);
    assert_eq!(g.w.resolve_player("ann"), None);
}

#[test]
fn name_collisions_refuse_atomically_in_mush_voice() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.add_alias(ann, "Annie").unwrap();
    // A trailing alias collision must refuse BEFORE anything mutates.
    let out = g.run(ann, "@name me=Anna;Bob");
    assert_error_contains(&out, ann, "That name is already in use.");
    let o = g.w.get(ann).unwrap();
    assert_eq!(o.name, "Ann", "no partial rename");
    assert!(
        o.aliases.iter().any(|a| a == "Annie"),
        "aliases untouched: {:?}",
        o.aliases
    );
    // Renaming straight onto another player's name: same voice, no change.
    let out = g.run(ann, "@name me=Bob");
    assert_error_contains(&out, ann, "That name is already in use.");
    assert_eq!(g.w.get(ann).unwrap().name, "Ann");
    // Non-controllers are denied.
    let out = g.run(ann, "@name Bob=Robert");
    assert_error_contains(&out, ann, "Permission denied.");
}

// ---------------------------------------------------------------------
// Movement failure voice + custom messages
// ---------------------------------------------------------------------

#[test]
fn move_failures_are_mush_voice_and_unannounced() {
    let mut g = Game::new();
    let ann = g.ann;
    // Exit whose destination was destroyed after linking: walking it fails
    // politely, and the room never hears a departure that didn't happen.
    g.run(GOD, "@dig Doomed=down;d");
    let doomed = g.find("Doomed");
    g.w.destroy(doomed).unwrap();
    g.w.sweep();
    let out = g.run(ann, "down");
    assert_error_contains(&out, ann, "You can't go that way.");
    assert!(
        room_texts(&out, LIMBO).is_empty(),
        "no departure announced: {:?}",
        room_texts(&out, LIMBO)
    );
    assert_eq!(g.loc(ann), Some(LIMBO));
    // @teleport into something you carry: MUSH voice, no raw cycle error,
    // no phantom "has left".
    g.w.create(ObjKind::Thing, "orb", GOD, Some(LIMBO)).unwrap();
    g.run(GOD, "get orb");
    let out = g.run(GOD, "@teleport orb");
    assert_error_contains(&out, GOD, "You can't go there.");
    let all = actor_texts(&out, GOD).join("\n");
    assert!(
        !all.contains("containment cycle"),
        "raw WorldError leaked: {all}"
    );
    assert!(
        room_texts(&out, LIMBO)
            .iter()
            .all(|t| !t.contains("has left")),
        "no departure spam: {:?}",
        room_texts(&out, LIMBO)
    );
}

#[test]
fn custom_move_messages() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(GOD, "@dig Garden=gate");
    let garden = g.find("Garden");
    g.run(GOD, "@set gate/succ=You slip through the gate.");
    g.run(GOD, "@set gate/osucc=slips through the gate.");
    g.run(GOD, "@set gate/odrop=arrives smelling of roses.");
    let out = g.run(ann, "gate");
    assert_eq!(g.loc(ann), Some(garden));
    assert_error_contains(&out, ann, "You slip through the gate.");
    assert!(
        room_texts(&out, LIMBO)
            .iter()
            .any(|t| t == "Ann slips through the gate."),
        "osucc: {:?}",
        room_texts(&out, LIMBO)
    );
    assert!(
        room_texts(&out, garden)
            .iter()
            .any(|t| t == "Ann arrives smelling of roses."),
        "odrop: {:?}",
        room_texts(&out, garden)
    );
}

// ---------------------------------------------------------------------
// Speech lock + lock-type contract
// ---------------------------------------------------------------------

#[test]
fn speech_lock_gates_room_speech() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // Licensed to emit, so the lock is what refuses her below.
    g.w.set_flag(ann, Flags::SPOOF, true).unwrap();
    let out = g.run(GOD, "@lock/speech here=#1");
    assert_error_contains(&out, GOD, "Locked.");
    for line in [
        "say hi",
        ":waves.",
        "\\A hush falls.",
        "semipose 's lips move.",
    ] {
        let out = g.run(ann, line);
        assert_error_contains(&out, ann, "You can't speak here.");
        assert!(
            room_texts(&out, LIMBO).is_empty(),
            "narrative escaped a speech lock: {:?}",
            out.events()
        );
    }
    // God passes his own lock.
    let out = g.run(GOD, "say order restored");
    assert!(
        room_texts(&out, LIMBO)
            .iter()
            .any(|t| t == "order restored"),
        "{:?}",
        room_texts(&out, LIMBO)
    );
    // Whisper and page are not room speech.
    let out = g.run(ann, "whisper Bob=psst");
    assert_error_contains(&out, ann, "You whisper \"psst\" to Bob.");
    let _ = bob;
}

/// Put `name`=`value` on `id` carrying `flags`, owned by God. `@set/flag` is
/// the in-game writer, but it is staff-only for the read guards and refuses
/// module-owned namespaces, so probes that want a flagged `wod:*` attribute
/// still set it through the World.
fn set_flagged_attr(g: &mut Game, id: ObjId, name: &str, value: &str, flags: AttrFlags) {
    let mut a = Attr::text(value, GOD);
    a.flags = flags;
    g.w.set_attr(id, name, a).unwrap();
}

/// A world where Ann carries `wod:secret`=`value` under `flags` and Limbo's
/// speech lock is `key`; returns what Ann gets back for trying to speak.
fn speech_probe(value: &str, flags: AttrFlags, key: &str) -> (Vec<String>, Vec<String>) {
    let mut g = Game::new();
    let ann = g.ann;
    set_flagged_attr(&mut g, ann, "wod:secret", value, flags);
    let set = g.run(GOD, &format!("@lock/speech here={key}"));
    assert_error_contains(&set, GOD, "Locked.");
    let out = g.run(ann, "say hi");
    (actor_texts(&out, ann), room_texts(&out, LIMBO))
}

#[test]
fn a_lock_key_cannot_probe_a_read_restricted_attribute() {
    // The unflagged baseline: an attribute lock is a real gate, and it is the
    // *value* that decides. This is the oracle the flags have to close.
    let (hit, room) = speech_probe("Ventrue", AttrFlags::empty(), "wod:secret:V*");
    assert!(
        hit.is_empty(),
        "an unflagged match must still pass: {hit:?}"
    );
    assert!(room.iter().any(|t| t == "hi"), "{room:?}");
    let (miss, room) = speech_probe("Tremere", AttrFlags::empty(), "wod:secret:V*");
    assert!(
        miss.iter().any(|t| t == "You can't speak here."),
        "an unflagged miss must still refuse: {miss:?}"
    );
    assert!(room.is_empty(), "{room:?}");

    for flag in [AttrFlags::WIZARD_ONLY, AttrFlags::SELF_ONLY] {
        // A key over a read-restricted attribute is refused, and refused
        // *identically* whether the value matches the glob or not: the two
        // outcomes differed above, so if they still differ here the lock is a
        // one-bit read of an attribute `examine` would not show.
        let (hit, hit_room) = speech_probe("Ventrue", flag, "wod:secret:V*");
        let (miss, miss_room) = speech_probe("Tremere", flag, "wod:secret:V*");
        assert!(
            hit.iter().any(|t| t == "You can't speak here."),
            "{flag:?} must fail closed: {hit:?}"
        );
        assert_eq!(hit, miss, "{flag:?} leaks the value through the refusal");
        assert!(
            hit_room.is_empty() && miss_room.is_empty(),
            "speech escaped"
        );

        // Negated, the term must still be false — not true. `Tremere` does
        // not match `V*`, so an ordinary `!` key would open here; the
        // restricted read has to poison the `!` above it instead of handing
        // back a plain `false` for it to invert.
        let (neg, neg_room) = speech_probe("Tremere", flag, "!wod:secret:V*");
        assert!(
            neg.iter().any(|t| t == "You can't speak here."),
            "{flag:?} negated into a pass: {neg:?}"
        );
        assert!(neg_room.is_empty(), "{neg_room:?}");

        // And it poisons the key it sits in rather than reading as one false
        // term: a disjunction whose other branch is reached only after the
        // restricted read does not open either.
        let (dis, dis_room) = speech_probe("Tremere", flag, "wod:secret:V*|#TRUE");
        assert!(
            dis.iter().any(|t| t == "You can't speak here."),
            "{flag:?} was absorbed as a plain false: {dis:?}"
        );
        assert!(dis_room.is_empty(), "{dis_room:?}");
    }

    // HIDDEN is the documented carve-out: `examine/all` shows a hidden
    // attribute to any examiner with no role test, so it is a display flag,
    // not a confidentiality boundary — and honouring it would let a player
    // defeat every attribute lock aimed at them by flagging their own
    // attribute. It still matches. Changing that is a deliberate act.
    let (hidden, room) = speech_probe("Ventrue", AttrFlags::HIDDEN, "wod:secret:V*");
    assert!(hidden.is_empty(), "HIDDEN must still match: {hidden:?}");
    assert!(room.iter().any(|t| t == "hi"), "{room:?}");
}

#[test]
fn a_page_lock_cannot_probe_a_read_restricted_attribute() {
    // Bob is a builder, not staff: he cannot `examine` Ann's WIZARD_ONLY
    // attribute, so he must not be able to spell it out one `@lock/page` at a
    // time either. Whether his page arrives is the bit he would be reading.
    for flag in [AttrFlags::WIZARD_ONLY, AttrFlags::SELF_ONLY] {
        let mut refusals = Vec::new();
        for value in ["Ventrue", "Tremere"] {
            let mut g = Game::new();
            let (ann, bob) = (g.ann, g.bob);
            set_flagged_attr(&mut g, ann, "wod:secret", value, flag);
            g.run(bob, "@lock/page me=wod:secret:V*");
            let out = g.run(ann, "page Bob=hello?");
            assert_error_contains(&out, ann, "does not wish to be disturbed");
            assert!(
                out.events().iter().all(|(a, _)| *a != Audience::Actor(bob)),
                "a refused page must deliver nothing: {:?}",
                out.events()
            );
            refusals.push(actor_texts(&out, ann));
        }
        assert_eq!(
            refusals[0], refusals[1],
            "{flag:?} leaks the value through the page refusal"
        );
    }
    // Unflagged, the same key still works as a lock in both directions.
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    set_flagged_attr(&mut g, ann, "wod:secret", "Ventrue", AttrFlags::empty());
    g.run(bob, "@lock/page me=wod:secret:V*");
    let out = g.run(ann, "page Bob=hello?");
    assert_error_contains(&out, ann, "You paged Bob");
}

#[test]
fn only_enforced_lock_types_are_offered() {
    let mut g = Game::new();
    // Lock types nothing checks yet must not be settable (a "Locked."
    // placebo would be a silent no-op security control).
    for t in ["enter", "use"] {
        let out = g.run(GOD, &format!("@lock/{t} me=#1"));
        assert_error_contains(&out, GOD, &format!("Unknown switch \"/{t}\""));
    }
    // Every offered type really locks.
    for t in [
        "basic", "drop", "give", "page", "speech", "teleport", "zone", "mail",
    ] {
        let out = g.run(GOD, &format!("@lock/{t} me=#1"));
        assert_error_contains(&out, GOD, "Locked.");
    }
}

#[test]
fn players_can_set_and_remove_their_mail_arrival_lock() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "@lock/mail me=#FALSE");
    assert_error_contains(&out, ann, "Locked.");
    assert_eq!(
        g.w.get(ann).unwrap().locks.get(&mush_core::LockType::Mail),
        Some(&mush_core::LockExpr::Const(false))
    );
    let out = g.run(ann, "@unlock/mail me");
    assert_error_contains(&out, ann, "Unlocked.");
    assert!(
        !g.w.get(ann)
            .unwrap()
            .locks
            .contains_key(&mush_core::LockType::Mail)
    );
}

// ---------------------------------------------------------------------
// page targeting, @link forms, drop/give locks, zones, ambiguity
// ---------------------------------------------------------------------

#[test]
fn page_dbref_must_target_an_actor() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // Paging a room by dbref is refused (no lock probing, no ghost pages).
    let out = g.run(ann, "page #0=hello?");
    assert_error_contains(&out, ann, "I don't recognize that player.");
    // A real actor by dbref works.
    let out = g.run(ann, &format!("page #{}=hi", bob.0));
    assert_error_contains(&out, ann, "You paged Bob");
}

#[test]
fn link_home_form_requires_authority() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(GOD, "@dig Sanctum");
    let sanctum = g.find("Sanctum");
    // Ann may not home herself into a wizard's private room.
    let out = g.run(ann, &format!("@link me=#{}", sanctum.0));
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(g.w.get(ann).unwrap().home, Some(LIMBO));
    // JUMP_OK doubles as link-ok (same gate as the exit form).
    g.run(GOD, &format!("@set #{}=JUMP_OK", sanctum.0));
    let out = g.run(ann, &format!("@link me=#{}", sanctum.0));
    assert_error_contains(&out, ann, "Home set.");
    assert_eq!(g.w.get(ann).unwrap().home, Some(sanctum));
}

#[test]
fn link_exit_must_target_room() {
    let mut g = Game::new();
    g.run(GOD, "@open west;w");
    let out = g.run(GOD, "@link west=Bob"); // a player, not a room
    assert_error_contains(&out, GOD, "Exits can only be linked to rooms.");
}

#[test]
fn drop_lock_via_command() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "cursed ring", ann, Some(ann))
        .unwrap();
    let out = g.run(ann, "@lock/drop cursed ring=#1"); // only God may drop it
    assert_error_contains(&out, ann, "Locked.");
    let out = g.run(ann, "drop cursed ring");
    assert_error_contains(&out, ann, "You can't drop that.");
    assert_eq!(g.loc(g.find("cursed ring")), Some(ann));
}

#[test]
fn give_to_enter_ok_thing() {
    let mut g = Game::new();
    let ann = g.ann;
    let coin = g.w.create(ObjKind::Thing, "coin", ann, Some(ann)).unwrap();
    let machine =
        g.w.create(ObjKind::Thing, "vending machine", GOD, Some(LIMBO))
            .unwrap();
    // Not ENTER_OK: refused.
    let out = g.run(ann, "give coin=vending machine");
    assert_error_contains(&out, ann, "You can't give things to that.");
    assert_eq!(g.loc(coin), Some(ann));
    // ENTER_OK opens the vending seam.
    g.w.set_flag(machine, Flags::ENTER_OK, true).unwrap();
    let out = g.run(ann, "give coin=vending machine");
    assert_error_contains(&out, ann, "You give coin to vending machine.");
    assert_eq!(g.loc(coin), Some(machine));
}

#[test]
fn zone_lock_admits_non_controller_through_zone_cmd() {
    let mut g = Game::new();
    let ann = g.ann;
    let zmo =
        g.w.create(ObjKind::Thing, "District", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(zmo, Flags::ZONE_MASTER, true).unwrap();
    let toy = g.w.create(ObjKind::Thing, "toy", ann, Some(ann)).unwrap();
    // Ann controls the toy but not the ZMO, and there is no zone lock yet.
    let out = g.run(ann, "@zone toy=District");
    assert_error_contains(&out, ann, "Permission denied.");
    // The ZMO's @lock/zone admits Ann: now the command passes.
    g.w.get_mut(zmo)
        .unwrap()
        .locks
        .insert(mush_core::LockType::Zone, mush_core::LockExpr::Is(ann));
    let out = g.run(ann, "@zone toy=District");
    assert_error_contains(&out, ann, "Zoned.");
    assert_eq!(g.w.get(toy).unwrap().zone, Some(zmo));
}

#[test]
fn ambiguous_object_match_reports_classic_error() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "sword", GOD, Some(LIMBO))
        .unwrap();
    g.w.create(ObjKind::Thing, "sword", GOD, Some(LIMBO))
        .unwrap();
    let out = g.run(ann, "get sword");
    assert_error_contains(&out, ann, "I don't know which one you mean!");
}

#[test]
fn room_contents_use_primary_name() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.create(ObjKind::Thing, "lever;switch", GOD, Some(LIMBO))
        .unwrap();
    let out = g.run(ann, "look");
    let rv = out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Room(rv) => Some(rv.clone()),
            _ => None,
        })
        .expect("room view");
    assert!(
        rv.contents.iter().any(|c| c.name == "lever"),
        "{:?}",
        rv.contents
    );
    assert!(rv.contents.iter().all(|c| c.name != "lever;switch"));
}

// ---------------------------------------------------------------------
// Misc dispatch details
// ---------------------------------------------------------------------

#[test]
fn think_is_private_and_l_abbreviates_look() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "think must remember the ritual");
    assert!(out.events().iter().all(|(a, _)| *a == Audience::Actor(ann)));
    assert_error_contains(&out, ann, "must remember the ritual");
    // "l" (exact alias) and "lo" (unambiguous prefix) both reach look.
    for line in ["l", "lo"] {
        let out = g.run(ann, line);
        assert!(
            out.events()
                .iter()
                .any(|(_, e)| matches!(e, OutputEvent::Room(_))),
            "{line:?} should render the room"
        );
    }
}

#[test]
fn empty_and_missing_args_error_cleanly() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "say");
    assert_error_contains(&out, ann, "Say what?");
    let out = g.run(ann, "whisper Bob");
    assert_error_contains(&out, ann, "Whisper what?");
    let out = g.run(ann, "get");
    assert_error_contains(&out, ann, "Get what?");
    let out = g.run(ann, "give coin");
    assert_error_contains(&out, ann, "Give what to whom?");
    let out = g.run(ann, "@teleport");
    assert_error_contains(&out, ann, "Teleport where?");
}

// ---------------------------------------------------------------------
// @ignore delivery shaping (M3): silent page/whisper gag
// ---------------------------------------------------------------------

#[test]
fn ignored_page_and_whisper_drop_silently() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    // Bob mutes Ann.
    let out = g.run(bob, "@ignore Ann");
    assert_error_contains(&out, bob, "You are now ignoring Ann.");

    // Ann pages Bob: Ann gets the NORMAL confirmation (never told she is
    // ignored); Bob receives nothing at all.
    let out = g.run(ann, "page Bob=secret ping");
    assert_error_contains(&out, ann, "You paged Bob with 'secret ping'.");
    assert!(
        actor_texts(&out, bob).is_empty(),
        "gagged page must deliver nothing to the target: {:?}",
        out.events()
    );

    // Whisper likewise (same room).
    let out = g.run(ann, "whisper Bob=psst");
    assert_error_contains(&out, ann, "You whisper \"psst\" to Bob.");
    assert!(
        actor_texts(&out, bob).is_empty(),
        "gagged whisper must deliver nothing to the target"
    );

    // Staff cannot be gagged: a page from God delivers even if Bob's list
    // somehow contained him (adding staff is refused up front anyway).
    let out = g.run(GOD, "page Bob=staff line");
    assert!(
        actor_texts(&out, bob).iter().any(|t| t == "staff line"),
        "staff pages must always deliver"
    );

    // Lifting the mute restores delivery.
    g.run(bob, "@ignore/clear Ann");
    let out = g.run(ann, "page Bob=hello again");
    assert!(
        actor_texts(&out, bob).iter().any(|t| t == "hello again"),
        "cleared mute must deliver again: {:?}",
        out.events()
    );
}

// ---------------------------------------------------------------------
// Help topics (M3): prose topics with command precedence
// ---------------------------------------------------------------------

#[test]
fn help_serves_topics_with_command_precedence() {
    let mut g = Game::new();
    let ann = g.ann;
    g.reg
        .add_help_topic("building", "Building Things", "Dig rooms with @dig.");
    // A topic deliberately shadowing a command name: the command must win.
    g.reg
        .add_help_topic("look", "WRONG", "This must never be served.");

    // Topic lookup (case-insensitive).
    let out = g.run(ann, "help BUILDING");
    assert_error_contains(&out, ann, "Building Things");
    assert_error_contains(&out, ann, "Dig rooms with @dig.");

    // Exact command name wins over the identically named topic.
    let out = g.run(ann, "help look");
    let texts = actor_texts(&out, ann);
    assert!(
        texts.iter().any(|t| t.starts_with("look")),
        "command help expected: {texts:?}"
    );
    assert!(
        !texts
            .iter()
            .any(|t| t.contains("This must never be served")),
        "topic must not shadow the command: {texts:?}"
    );

    // Bare help lists commands AND topics.
    let out = g.run(ann, "help");
    let texts = actor_texts(&out, ann);
    assert!(
        texts.iter().any(|t| t.contains("Topics")),
        "topic section expected: {texts:?}"
    );
    assert!(
        texts.iter().any(|t| t.contains("building")),
        "topic name expected in listing: {texts:?}"
    );

    // Unknown names still error.
    let out = g.run(ann, "help nonesuch");
    assert_error_contains(&out, ann, "No help available");
}

// ---- Interface plan I11: the notice seam + the page producer ---------------

#[test]
fn notice_seam_bounds_text_on_a_char_boundary_mints_monotonic_ids_and_maps_the_action() {
    let mut out = mush_core::Outbox::new();
    // Two bytes per char: twice the cap, so the cut must land on a boundary.
    let long = "é".repeat(mush_proto::MAX_NOTICE_TEXT_BYTES);
    out.notice_to_actor(
        GOD,
        1234,
        mush_proto::NoticeSeverity::Warn,
        "alert",
        long,
        Some(("Open", "@econ/alerts #7")),
    );
    out.notice_info_to_actor(GOD, 1235, "page", "short", None);
    let notices: Vec<_> = out
        .events()
        .iter()
        .filter_map(|(a, e)| match e {
            OutputEvent::Notice {
                id,
                severity,
                category,
                text,
                action,
                ts,
            } if *a == Audience::Actor(GOD) => Some((
                *id,
                *severity,
                category.to_string(),
                text.to_plain_text(),
                action.clone(),
                *ts,
            )),
            _ => None,
        })
        .collect();
    assert_eq!(notices.len(), 2);
    let (id0, sev0, cat0, text0, act0, ts0) = &notices[0];
    assert_eq!(*sev0, mush_proto::NoticeSeverity::Warn);
    assert_eq!(cat0, "alert");
    assert!(
        text0.len() <= mush_proto::MAX_NOTICE_TEXT_BYTES,
        "bounded: {} bytes",
        text0.len()
    );
    assert!(
        !text0.is_empty() && text0.chars().all(|c| c == 'é'),
        "cut on a char boundary, never mid-char"
    );
    assert_eq!(
        act0.as_ref()
            .map(|a| (a.label.as_str(), a.prefill.as_str())),
        Some(("Open", "@econ/alerts #7"))
    );
    assert_eq!(*ts0, 1234);
    let (id1, sev1, cat1, text1, act1, _) = &notices[1];
    assert!(id1 > id0, "ids are monotonic");
    assert_eq!(*sev1, mush_proto::NoticeSeverity::Info);
    assert_eq!(cat1, "page");
    assert_eq!(text1, "short");
    assert!(act1.is_none());
}

#[test]
fn a_page_lands_a_reply_ready_notice_on_the_target_never_the_sender_nor_via_an_ignored_sender() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let out = g.run(ann, "page Bob=hi there");
    let notice = out.events().iter().find_map(|(a, e)| match e {
        OutputEvent::Notice {
            category,
            text,
            action,
            ..
        } if *a == Audience::Actor(bob) && category.as_str() == "page" => {
            Some((text.to_plain_text(), action.clone()))
        }
        _ => None,
    });
    let (text, action) = notice.expect("a page lands a notice on the target");
    assert!(text.contains("pages: hi there"), "{text}");
    assert_eq!(
        action.as_ref().map(|a| a.prefill.as_str()),
        Some("page Ann="),
        "the reply is ready to type"
    );
    assert!(
        !out.events()
            .iter()
            .any(|(a, e)| *a == Audience::Actor(ann) && matches!(e, OutputEvent::Notice { .. })),
        "nothing on the sender's surface"
    );
    // An ignored sender's page is dropped silently — no line, no notice.
    g.run(bob, "@ignore Ann");
    let out = g.run(ann, "page Bob=still there?");
    assert!(
        !out.events()
            .iter()
            .any(|(a, e)| *a == Audience::Actor(bob) && matches!(e, OutputEvent::Notice { .. })),
        "an ignored sender's page never notifies"
    );
}

// ---------------------------------------------------------------------
// @set/flag: the writer for attribute flags
// ---------------------------------------------------------------------

/// The flags on `id`'s attribute `name`, or a panic if it is gone.
fn attr_flags(g: &Game, id: ObjId, name: &str) -> AttrFlags {
    g.w.get(id)
        .and_then(|o| o.attrs.get(name))
        .unwrap_or_else(|| panic!("no {name} on {id}"))
        .flags
}

#[test]
fn a_wizard_can_flag_an_attribute_wizard_only_and_take_it_back() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(ann, "@set me/diary=dear diary");
    let out = g.run(GOD, "@set/flag Ann/diary=wizard_only");
    assert_error_contains(&out, GOD, "diary - WIZARD_ONLY set.");
    assert_eq!(attr_flags(&g, ann, "diary"), AttrFlags::WIZARD_ONLY);

    // The owner is not exempt: WIZARD_ONLY is withheld from her own examine,
    // with or without /all.
    let all = actor_texts(&g.run(ann, "examine me"), ann).join("\n");
    assert!(!all.contains("dear diary"), "{all}");
    let all = actor_texts(&g.run(ann, "examine/all me"), ann).join("\n");
    assert!(!all.contains("dear diary"), "{all}");
    // Staff see the value and the flag that is hiding it.
    let all = actor_texts(&g.run(GOD, "examine/all Ann"), GOD).join("\n");
    assert!(all.contains("dear diary"), "{all}");
    assert!(
        all.contains("WIZARD_ONLY"),
        "examine must name the flag: {all}"
    );

    let out = g.run(GOD, "@set/flag Ann/diary=!wizard_only");
    assert_error_contains(&out, GOD, "diary - WIZARD_ONLY cleared.");
    assert!(attr_flags(&g, ann, "diary").is_empty());
    let all = actor_texts(&g.run(ann, "examine me"), ann).join("\n");
    assert!(
        all.contains("dear diary"),
        "clearing must give it back: {all}"
    );
}

#[test]
fn a_player_cannot_set_or_clear_the_read_guards_on_their_own_attribute() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(ann, "@set me/diary=dear diary");
    // She controls the attribute and may rewrite its value, but the two bits
    // a lock key refuses to read through are not hers to move — otherwise
    // every attribute lock aimed at her is one `@set/flag` from useless.
    for spelling in ["wizard_only", "WIZARD_ONLY", "self_only", "Self_Only"] {
        let out = g.run(ann, &format!("@set/flag me/diary={spelling}"));
        assert_error_contains(&out, ann, "Permission denied.");
    }
    assert!(attr_flags(&g, ann, "diary").is_empty());

    // And not in the clearing direction either, once staff have set one.
    g.run(GOD, "@set/flag Ann/diary=self_only");
    let out = g.run(ann, "@set/flag me/diary=!self_only");
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(attr_flags(&g, ann, "diary"), AttrFlags::SELF_ONLY);
}

#[test]
fn self_only_set_by_staff_hides_from_other_examiners_but_not_the_object() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    g.run(ann, "@set me/diary=dear diary");
    g.w.get_mut(bob).unwrap().powers = Powers::EXAMINE_ALL;
    let all = actor_texts(&g.run(bob, "examine/all Ann"), bob).join("\n");
    assert!(all.contains("dear diary"), "baseline: {all}");

    let out = g.run(GOD, "@set/flag Ann/diary=self_only");
    assert_error_contains(&out, GOD, "diary - SELF_ONLY set.");
    let all = actor_texts(&g.run(bob, "examine/all Ann"), bob).join("\n");
    assert!(!all.contains("dear diary"), "SELF_ONLY leaked: {all}");
    let all = actor_texts(&g.run(ann, "examine me"), ann).join("\n");
    assert!(
        all.contains("dear diary"),
        "the object still reads it: {all}"
    );
}

#[test]
fn a_player_may_flag_their_own_attribute_hidden_without_moving_a_lock_over_it() {
    // HIDDEN stays a controller tool, which is only safe because the lock
    // layer ignores it: flagging it must not change whether a third party's
    // key opens, in the plain form or the negated one.
    let mut outcomes = Vec::new();
    for key in ["secret:V*", "!secret:V*"] {
        let mut g = Game::new();
        let ann = g.ann;
        g.run(ann, "@set me/secret=Ventrue");
        let set = g.run(GOD, &format!("@lock/speech here={key}"));
        assert_error_contains(&set, GOD, "Locked.");
        let before = room_texts(&g.run(ann, "say hi"), LIMBO);

        let out = g.run(ann, "@set/flag me/secret=hidden");
        assert_error_contains(&out, ann, "secret - HIDDEN set.");
        assert_eq!(attr_flags(&g, ann, "secret"), AttrFlags::HIDDEN);

        let after = room_texts(&g.run(ann, "say hi"), LIMBO);
        assert_eq!(before, after, "HIDDEN moved the {key} lock: {before:?}");
        outcomes.push(after);
    }
    // Not vacuous: the two keys really do decide differently.
    assert!(outcomes[0].iter().any(|t| t == "hi"), "{outcomes:?}");
    assert!(outcomes[1].is_empty(), "{outcomes:?}");
}

#[test]
fn an_attribute_flag_survives_a_value_write_and_reaches_the_write_batch() {
    let mut g = Game::new();
    let ann = g.ann;
    g.run(ann, "@set me/diary=dear diary");
    let _ = g.w.take_dirty();
    let out = g.run(ann, "@set/flag me/diary=hidden");
    assert_error_contains(&out, ann, "diary - HIDDEN set.");
    assert!(
        g.w.take_dirty().contains(&ann),
        "a flag write must dirty the object, or the batch never carries it"
    );

    // The ordinary value path keeps the flag (the `existing_flags` carry).
    let out = g.run(ann, "@set me/diary=second entry");
    assert_error_contains(&out, ann, "diary - Set.");
    assert_eq!(attr_flags(&g, ann, "diary"), AttrFlags::HIDDEN);

    // And the persisted object doc re-hydrates with it.
    let json = serde_json::to_string(g.w.get(ann).unwrap()).unwrap();
    let back: mush_core::Obj = serde_json::from_str(&json).unwrap();
    let attr = back.attrs.get("diary").unwrap();
    assert!(attr.flags.contains(AttrFlags::HIDDEN), "{json}");
    assert_eq!(
        attr.value,
        mush_core::AttrValue::Text("second entry".to_string())
    );
}

#[test]
fn set_flag_refuses_a_missing_attribute_an_unknown_name_and_the_object_form() {
    let mut g = Game::new();
    let ann = g.ann;
    let out = g.run(ann, "@set/flag me/diary=hidden");
    assert_error_contains(&out, ann, "diary - No such attribute.");
    g.run(ann, "@set me/diary=dear diary");
    let out = g.run(ann, "@set/flag me/diary=sneaky");
    assert_error_contains(&out, ann, "I don't understand the attribute flag");
    let out = g.run(ann, "@set/flag me/diary=");
    assert_error_contains(&out, ann, "Set which attribute flag?");
    // `/flag` over the object-flag form is a typo, not a DARK write.
    let out = g.run(ann, "@set/flag me=DARK");
    assert_error_contains(&out, ann, "object flag, not an attribute flag");
    assert!(!g.w.get(ann).unwrap().flags.contains(Flags::DARK));
    assert!(attr_flags(&g, ann, "diary").is_empty());
}

/// **A switch alias** (2026-11-17, the US-spelling renames): a typed `/alias`
/// passes the switch gate and reaches the handler as its canonical switch, the
/// registry refuses an alias row that names no switch or shadows one, and the
/// help header lists the alias.
#[test]
fn a_switch_alias_reaches_the_handler_as_its_canonical_switch() {
    use mush_core::{CommandSpec, Ctx, RegistryError};
    use std::sync::Arc;

    let spec = |aliases: Vec<(&str, &str)>| CommandSpec {
        name: "+sign".into(),
        switches: vec!["enroll".into(), "list".into()],
        switch_aliases: aliases
            .into_iter()
            .map(|(alias, canonical)| (alias.into(), canonical.into()))
            .collect(),
        ..CommandSpec::default()
    };
    let echo = || {
        Arc::new(|ctx: &mut Ctx<'_>| {
            let seen: Vec<&str> = ctx.switches.iter().collect();
            ctx.out
                .info(ctx.actor, format!("switches: {}", seen.join(",")));
            Ok(())
        })
    };
    let mut g = Game::new();
    let ann = g.ann;
    g.reg
        .register(spec(vec![("enrol", "enroll")]), echo())
        .expect("a well-formed alias registers");
    for line in ["+sign/enroll", "+sign/enrol", "+sign/ENROL"] {
        let out = g.run(ann, line);
        assert_eq!(actor_texts(&out, ann), vec!["switches: enroll"], "{line}");
    }
    let out = g.run(ann, "+sign/enrolment");
    assert_error_contains(&out, ann, "Unknown switch \"/enrolment\"");

    let mut reg = Registry::new();
    assert!(matches!(
        reg.register(spec(vec![("enrol", "join")]), echo()),
        Err(RegistryError::SwitchAlias(_))
    ));
    assert!(matches!(
        reg.register(spec(vec![("list", "enroll")]), echo()),
        Err(RegistryError::SwitchAlias(_))
    ));

    let header = mush_core::commands::info::help_entry(&g.reg, &g.w, ann, "+sign")
        .expect("+sign has help")
        .header;
    assert!(
        header.contains("(switch aliases: /enrol = /enroll)"),
        "{header}"
    );
}

// ---------------------------------------------------------------------
// Tier 1C security regressions: CORE-M1, CORE-M3, CORE-M4
// ---------------------------------------------------------------------

#[test]
fn core_m1_non_wizard_attr_count_and_byte_caps_enforced() {
    let mut g = Game::new();
    let ann = g.ann;
    let bag = g.w.create(ObjKind::Thing, "bag", ann, Some(LIMBO)).unwrap();

    // Fill up to the per-object attribute count cap.
    for i in 0..mush_core::attr::MAX_ATTRS_PER_OBJECT {
        let out = g.run(ann, &format!("@set bag/k{i}=v"));
        assert_error_contains(&out, ann, &format!("k{i} - Set."));
    }
    // One more distinct attribute fails for a mortal.
    let out = g.run(ann, "@set bag/overflow=v");
    assert_error_contains(&out, ann, "Too many attributes");
    assert!(g.w.get(bag).unwrap().attrs.get("overflow").is_none());

    // Updating an existing attribute at the count cap still works.
    let out = g.run(ann, "@set bag/k0=updated");
    assert_error_contains(&out, ann, "k0 - Set.");

    // Clearing an attribute frees a slot.
    let out = g.run(ann, "@set bag/k0=");
    assert_error_contains(&out, ann, "k0 - Cleared.");
    let out = g.run(ann, "@set bag/overflow=v");
    assert_error_contains(&out, ann, "overflow - Set.");

    // Wizards bypass the non-Wizard quota.
    let out = g.run(GOD, "@set bag/wiz_extra=ok");
    assert_error_contains(&out, GOD, "wiz_extra - Set.");

    // Byte cap enforced on both `@set` and `@desc` for non-Wizards.
    let chest =
        g.w.create(ObjKind::Thing, "chest", ann, Some(LIMBO))
            .unwrap();
    let chunk = "x".repeat(64 * 1024);
    for i in 0..3 {
        let out = g.run(ann, &format!("@set chest/b{i}={chunk}"));
        assert_error_contains(&out, ann, &format!("b{i} - Set."));
    }
    let big = "y".repeat(70 * 1024);
    let out = g.run(ann, &format!("@set chest/b3={big}"));
    assert_error_contains(&out, ann, "Attribute storage limit exceeded");
    assert!(g.w.get(chest).unwrap().attrs.get("b3").is_none());

    let out = g.run(ann, &format!("@desc chest={big}"));
    assert_error_contains(&out, ann, "Attribute storage limit exceeded");
    assert!(g.w.get(chest).unwrap().attrs.get("desc").is_none());

    // Over-long attribute name rejected for non-Wizards.
    let long_name = "a".repeat(mush_core::attr::MAX_ATTR_NAME_BYTES + 1);
    let out = g.run(ann, &format!("@set chest/{long_name}=v"));
    assert_error_contains(&out, ann, "Attribute name is too long");
}

#[test]
fn core_m3_name_validates_player_renames_aliases_and_caps_alias_count() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.add_alias(ann, "Annie").unwrap();

    // Reserved names rejected as primary name and as trailing aliases (atomically).
    for bad in [
        "@name me=admin",
        "@name me=STAFF",
        "@name me=wizard",
        "@name me=system",
        "@name me=Anna;admin",
        "@name me=Anna;staff",
        "@name me=Anna;me",
    ] {
        let out = g.run(ann, bad);
        assert_error_contains(&out, ann, "reserved");
        assert_eq!(g.w.get(ann).unwrap().name, "Ann", "atomic refusal: {bad}");
    }

    // Forbidden characters (`=`, control chars, BiDi, leading ref/command prefixes).
    for bad in [
        "@name me=Ann=Evil",
        "@name me=Ann\x07",
        "@name me=Ann\nFake",
        "@name me=Ann\u{202E}rev",
        "@name me=#1",
        "@name me=*Bob",
        "@name me=@wall",
        "@name me=Anna;Bad=Alias",
    ] {
        let out = g.run(ann, bad);
        assert!(
            !actor_texts(&out, ann).iter().any(|t| t == "Name set."),
            "must reject `{bad:?}`: {:?}",
            actor_texts(&out, ann)
        );
        assert_eq!(g.w.get(ann).unwrap().name, "Ann");
    }

    // Excessive length rejected.
    let long = "A".repeat(mush_core::world::MAX_PLAYER_NAME_CHARS + 1);
    let out = g.run(ann, &format!("@name me={long}"));
    assert_error_contains(&out, ann, "too long");
    assert_eq!(g.w.get(ann).unwrap().name, "Ann");

    // Alias count cap (<= 10) enforced atomically; 10 aliases succeed.
    let eleven = (0..11)
        .map(|i| format!("al{i:02}"))
        .collect::<Vec<_>>()
        .join(";");
    let out = g.run(ann, &format!("@name me=Anna;{eleven}"));
    assert_error_contains(&out, ann, "Too many aliases");
    assert_eq!(g.w.get(ann).unwrap().name, "Ann", "no partial rename");

    let ten = (0..10)
        .map(|i| format!("al{i:02}"))
        .collect::<Vec<_>>()
        .join(";");
    let out = g.run(ann, &format!("@name me=Anna;{ten}"));
    assert_error_contains(&out, ann, "Name set.");
    assert_eq!(g.w.get(ann).unwrap().aliases.len(), 10);
}

#[test]
fn core_m4_examine_gates_distant_and_dark_objects_for_non_controllers() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);
    let vault_room = g.w.create(ObjKind::Room, "Vault", GOD, None).unwrap();
    let distant_relic =
        g.w.create(ObjKind::Thing, "relic", GOD, Some(vault_room))
            .unwrap();
    let dark_thing =
        g.w.create(ObjKind::Thing, "shade", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(dark_thing, Flags::DARK, true).unwrap();
    g.w.set_flag(bob, Flags::DARK, true).unwrap();

    // Distant room / object / player via #dbref or *name must answer NoMatch
    // (no existence/owner oracle).
    for cmd in [
        format!("examine #{}", vault_room.0),
        format!("examine #{}", distant_relic.0),
    ] {
        let out = g.run(ann, &cmd);
        assert_error_contains(&out, ann, "I don't see that here.");
        let all = actor_texts(&out, ann).join("\n");
        assert!(!all.contains("is owned by"), "must not leak owner: {all}");
    }

    // Same-room DARK object and DARK player via name, #dbref, or *name answer NoMatch.
    for cmd in [
        "examine shade".to_string(),
        format!("examine #{}", dark_thing.0),
        "examine Bob".to_string(),
        "examine *Bob".to_string(),
        format!("examine #{}", bob.0),
    ] {
        let out = g.run(ann, &cmd);
        assert_error_contains(&out, ann, "I don't see that here.");
        let all = actor_texts(&out, ann).join("\n");
        assert!(!all.contains("is owned by"), "must not leak DARK: {all}");
    }

    // Distant non-DARK player via *name also answers NoMatch.
    g.w.set_flag(bob, Flags::DARK, false).unwrap();
    g.w.move_to(bob, vault_room).unwrap();
    let out = g.run(ann, "examine *Bob");
    assert_error_contains(&out, ann, "I don't see that here.");

    // Same-room non-DARK object keeps public examine working.
    let orb = g.w.create(ObjKind::Thing, "orb", GOD, Some(LIMBO)).unwrap();
    let out = g.run(ann, &format!("examine #{}", orb.0));
    assert_error_contains(&out, ann, "orb(#");
    assert_error_contains(&out, ann, "is owned by God(#1).");

    // Item carried in another same-room player's pocket is private (matching
    // `look`), so non-controllers cannot probe it by `#dbref` until dropped.
    g.w.move_to(bob, LIMBO).unwrap();
    let pocket_locket =
        g.w.create(ObjKind::Thing, "locket", bob, Some(bob))
            .unwrap();
    let out = g.run(ann, &format!("examine #{}", pocket_locket.0));
    assert_error_contains(&out, ann, "I don't see that here.");
    let all = actor_texts(&out, ann).join("\n");
    assert!(!all.contains("is owned by"), "must not leak carry: {all}");
    g.w.move_to(pocket_locket, LIMBO).unwrap();
    let out = g.run(ann, &format!("examine #{}", pocket_locket.0));
    assert_error_contains(&out, ann, "is owned by Bob(#");

    // In a DARK room Ann does not control, another occupant is hidden.
    g.w.set_flag(LIMBO, Flags::DARK, true).unwrap();
    let out = g.run(ann, &format!("examine #{}", orb.0));
    assert_error_contains(&out, ann, "I don't see that here.");
    // Standing in the DARK room, Ann can still publicly examine `here` itself.
    let out = g.run(ann, "examine here");
    assert_error_contains(&out, ann, "is owned by God(#1).");

    // Staff / SEE_HIDDEN and controllers retain access.
    g.w.get_mut(ann).unwrap().powers = Powers::SEE_HIDDEN;
    let out = g.run(ann, &format!("examine #{}", dark_thing.0));
    assert_error_contains(&out, ann, "is owned by God(#1).");
}

#[test]
fn ext_p1_1_delegated_builder_cannot_set_script_on_higher_role_or_escalate_via_chown() {
    let mut g = Game::new();
    let ann = g.ann; // Builder below
    g.w.set_flag(ann, Flags::BUILDER, true).unwrap();
    let royalty =
        g.w.create(ObjKind::Player, "Roy", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(royalty, Flags::ROYALTY, true).unwrap();

    let zmo = g.w.create(ObjKind::Thing, "ZMO", GOD, Some(LIMBO)).unwrap();
    g.w.set_flag(zmo, Flags::ZONE_MASTER, true).unwrap();
    g.w.get_mut(zmo)
        .unwrap()
        .locks
        .insert(mush_core::LockType::Zone, mush_core::LockExpr::Is(ann));

    let god_relic =
        g.w.create(ObjKind::Thing, "relic", GOD, Some(LIMBO))
            .unwrap();
    let roy_relic =
        g.w.create(ObjKind::Thing, "crown", royalty, Some(LIMBO))
            .unwrap();
    g.w.set_zone(god_relic, Some(zmo)).unwrap();
    g.w.set_zone(roy_relic, Some(zmo)).unwrap();

    // 1. ZMO delegation never lets a Builder touch a GOD-owned object at all,
    //    and blocks `script:*` writes even on a ZMO-delegated Royalty object
    //    (where plain attribute writes remain allowed).
    let out = g.run(ann, "@set relic/script:use=1+1");
    assert_error_contains(&out, ann, "Permission denied.");
    assert!(g.w.attr(god_relic, "script:use").is_none());

    let out = g.run(ann, "@set crown/note=ok");
    assert_error_contains(&out, ann, "note - Set.");
    let out = g.run(ann, "@set crown/script:use=1+1");
    assert_error_contains(&out, ann, "Permission denied.");
    assert!(g.w.attr(roy_relic, "script:use").is_none());

    // 2. `@chown` refuses lower-role CHOWN_ANY holders from transferring
    //    objects to or from a higher-role principal.
    let ann_gadget =
        g.w.create(ObjKind::Thing, "gadget", ann, Some(LIMBO))
            .unwrap();
    g.w.set_attr(ann_gadget, "script:use", Attr::text("1+1", ann))
        .unwrap();
    g.w.get_mut(ann).unwrap().powers = Powers::CHOWN_ANY;

    let out = g.run(ann, "@chown gadget=God");
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(g.w.get(ann_gadget).unwrap().owner, ann);

    let out = g.run(ann, "@chown relic=Ann");
    assert_error_contains(&out, ann, "Permission denied.");
    assert_eq!(g.w.get(god_relic).unwrap().owner, GOD);

    // 3. When God chowns an object carrying `script:*`, the object is
    //    automatically HALTED and the stored attribute keeps its original author.
    assert!(!g.w.get(ann_gadget).unwrap().flags.contains(Flags::HALTED));
    let out = g.run(GOD, "@chown gadget=God");
    assert_error_contains(&out, GOD, "halted");
    assert_eq!(g.w.get(ann_gadget).unwrap().owner, GOD);
    assert!(g.w.get(ann_gadget).unwrap().flags.contains(Flags::HALTED));
    assert_eq!(
        g.w.get(ann_gadget)
            .unwrap()
            .attrs
            .get("script:use")
            .unwrap()
            .owner,
        ann
    );
}

#[test]
fn p2_core_5_find_caps_pattern_length_and_handles_adversarial_globs_fast() {
    let mut g = Game::new();
    let ann = g.ann;
    g.w.set_flag(ann, Flags::BUILDER, true).unwrap();

    // Oversized pattern is refused cleanly.
    let too_long = "a".repeat(mush_core::lock::MAX_LOCK_GLOB_LEN + 1);
    let out = g.run(ann, &format!("@find {too_long}"));
    assert_error_contains(&out, ann, "too long");

    // Hostile backtracking glob against long object names finishes fast.
    let long_name = "a".repeat(4_096);
    g.w.create(ObjKind::Thing, &long_name, ann, Some(LIMBO))
        .unwrap();
    let hostile = format!("*{}b*", "a".repeat(120));
    let start = std::time::Instant::now();
    let out = g.run(ann, &format!("@find {hostile}"));
    assert!(
        start.elapsed() < std::time::Duration::from_millis(200),
        "@find took too long on adversarial glob: {:?}",
        start.elapsed()
    );
    assert_error_contains(&out, ann, "(0 found)");
}

#[test]
fn p2_core_6_ignore_macros_and_sheet_cannot_be_exfiltrated_via_examine_or_lock() {
    let mut g = Game::new();
    let (ann, bob) = (g.ann, g.bob);

    // 1. `@ignore` and `@macro` write SELF_ONLY attributes; `@lock/page` cannot
    //    probe whether Ann ignored Bob or read Ann's macros (even negated!).
    g.run(ann, "@ignore Bob");
    assert_eq!(attr_flags(&g, ann, "ignore"), AttrFlags::SELF_ONLY);
    g.run(ann, "@macro hi=say secret-phrase");
    assert_eq!(attr_flags(&g, ann, "macros"), AttrFlags::SELF_ONLY);

    // Also plant an unflagged legacy `sheet:tacsim` and `script:on_use` on Ann.
    g.w.set_attr(
        ann,
        "sheet:tacsim",
        Attr::json(serde_json::json!({"staff_secret": "mole"}), GOD),
    )
    .unwrap();
    g.w.set_attr(ann, "script:on_use", Attr::text("let secret = 1;", GOD))
        .unwrap();

    // `examine me` hides `sheet:*` from non-Wizard players (even unflagged
    // legacy sheets), while Wizard+ can still inspect them.
    let ann_ex = actor_texts(&g.run(ann, "examine me"), ann).join("\n");
    assert!(
        !ann_ex.contains("sheet:tacsim") && !ann_ex.contains("mole"),
        "examine me must hide sheet:* from non-Wizard players: {ann_ex}"
    );
    let god_ex = actor_texts(&g.run(GOD, "examine Ann"), GOD).join("\n");
    assert!(
        god_ex.contains("sheet:tacsim") && god_ex.contains("mole"),
        "Wizards must still see sheet:* in examine: {god_ex}"
    );

    // Bob tries `@lock/page me=<restricted>:*` and `!<restricted>:*` to probe
    // Ann's private/internal attrs; all must refuse identically (fail closed).
    for key in [
        "ignore:*",
        "!ignore:*",
        "macros:*secret*",
        "!macros:*secret*",
        "sheet:tacsim:*mole*",
        "!sheet:tacsim:*mole*",
        "script:on_use:*secret*",
        "!script:on_use:*secret*",
    ] {
        g.run(bob, &format!("@lock/page me={key}"));
        let out = g.run(ann, "page Bob=ping");
        assert_error_contains(&out, ann, "does not wish to be disturbed");
        assert!(
            out.events().iter().all(|(a, _)| *a != Audience::Actor(bob)),
            "restricted lock {key} must fail closed: {:?}",
            out.events()
        );
    }
}

#[test]
fn p2_core_12_teleport_blocks_exit_injection_room_targets_and_non_room_actor_dests() {
    let mut g = Game::new();
    let bob = g.bob; // Builder

    let own_room = g.w.create(ObjKind::Room, "OwnRoom", bob, None).unwrap();
    let own_room2 = g.w.create(ObjKind::Room, "OwnRoom2", bob, None).unwrap();
    let jump_ok = g.w.create(ObjKind::Room, "Plaza", GOD, None).unwrap();
    g.w.set_flag(jump_ok, Flags::JUMP_OK, true).unwrap();
    g.w.move_to(bob, own_room).unwrap();

    // Builder creates an exit in their own room.
    let my_exit =
        g.w.create(ObjKind::Exit, "north", bob, Some(own_room))
            .unwrap();

    // 1. Cannot inject an exit into an uncontrolled JUMP_OK room (even with
    //    TEL_ANYWHERE).
    let out = g.run(bob, &format!("@teleport #{}=#{}", my_exit.0, jump_ok.0));
    assert_error_contains(&out, bob, "Permission denied.");
    assert_eq!(g.loc(my_exit), Some(own_room));
    assert!(g.w.exits_of(jump_ok).is_empty());

    g.w.get_mut(bob).unwrap().powers = Powers::TEL_ANYWHERE;
    let out = g.run(bob, &format!("@teleport #{}=#{}", my_exit.0, jump_ok.0));
    assert_error_contains(&out, bob, "Permission denied.");
    assert!(g.w.exits_of(jump_ok).is_empty());

    // 2. Relocating an exit into another room the builder CONTROLS succeeds.
    let out = g.run(bob, &format!("@teleport #{}=#{}", my_exit.0, own_room2.0));
    assert_error_contains(&out, bob, "Teleported.");
    assert_eq!(g.loc(my_exit), Some(own_room2));
    assert!(g.w.exits_of(own_room2).contains(&my_exit));

    // 3. Rooms can never be teleported (prevents room-in-room corruption).
    let out = g.run(bob, &format!("@teleport #{}=#{}", own_room.0, jump_ok.0));
    assert_error_contains(&out, bob, "can't teleport a room");
    assert_eq!(g.loc(own_room), None);

    let out = g.run(GOD, &format!("@teleport #{}=#{}", own_room.0, jump_ok.0));
    assert_error_contains(&out, GOD, "can't teleport a room");
    assert_eq!(g.loc(own_room), None);

    // 4. Teleporting an actor "to" a carried thing (whose location is an
    //    actor, not a room) is rejected cleanly.
    let pocket =
        g.w.create(ObjKind::Thing, "pocket", bob, Some(bob))
            .unwrap();
    let out = g.run(GOD, &format!("@teleport *Ann=#{}", pocket.0));
    assert_error_contains(&out, GOD, "You can't go there.");
    assert_eq!(g.loc(g.ann), Some(LIMBO));
}

#[test]
fn p2_core_13_dark_and_perceive_cloak_hiding_across_look_whisper_get_give_who_and_ignore() {
    use mush_core::module::{EventHook, HookPoint, HookReadContext, Perceive, Registrar};
    use std::sync::Arc;

    struct CloakTarget(ObjId);
    impl EventHook for CloakTarget {
        fn perceives(
            &self,
            _ctx: &HookReadContext<'_>,
            observer: ObjId,
            subject: ObjId,
        ) -> Perceive {
            if subject == self.0 && observer != subject {
                Perceive::Conceal
            } else {
                Perceive::Abstain
            }
        }
    }

    let mut w = World::new_minimal();
    let hall = w.create(ObjKind::Room, "Hall", GOD, None).unwrap();
    let cellar = w.create(ObjKind::Room, "Cellar", GOD, None).unwrap();
    w.set_flag(cellar, Flags::DARK, true).unwrap();

    let ann = w.create(ObjKind::Player, "Ann", GOD, Some(hall)).unwrap();
    let bob = w.create(ObjKind::Player, "Bob", GOD, Some(hall)).unwrap();
    let dark_wiz = w
        .create(ObjKind::Player, "ShadowWiz", GOD, Some(hall))
        .unwrap();
    w.set_flag(dark_wiz, Flags::WIZARD | Flags::DARK, true)
        .unwrap();
    let cloaked_player = w
        .create(ObjKind::Player, "Cloaked", GOD, Some(hall))
        .unwrap();
    let ghost_player = w.create(ObjKind::Player, "Ghost", GOD, Some(hall)).unwrap();
    w.set_flag(ghost_player, Flags::DARK, true).unwrap();
    let _ghoul_player = w.create(ObjKind::Player, "Ghoul", GOD, Some(hall)).unwrap();

    let dark_thing = w
        .create(ObjKind::Thing, "darkgem", GOD, Some(hall))
        .unwrap();
    w.set_flag(dark_thing, Flags::DARK, true).unwrap();
    let visible_thing = w
        .create(ObjKind::Thing, "darkish", GOD, Some(hall))
        .unwrap();
    let cloaked_thing = w
        .create(ObjKind::Thing, "stealthbox", GOD, Some(hall))
        .unwrap();
    let dark_exit = w.create(ObjKind::Exit, "secret", GOD, Some(hall)).unwrap();
    w.set_flag(dark_exit, Flags::DARK, true).unwrap();
    let box_with_only_dark = w
        .create(ObjKind::Thing, "displaycase", GOD, Some(hall))
        .unwrap();
    let hidden_inside = w
        .create(ObjKind::Thing, "hiddenjewel", GOD, Some(box_with_only_dark))
        .unwrap();
    w.set_flag(hidden_inside, Flags::DARK, true).unwrap();

    let coin = w.create(ObjKind::Thing, "coin", ann, Some(ann)).unwrap();
    let remote_player = w
        .create(ObjKind::Player, "Remote", GOD, Some(cellar))
        .unwrap();
    let remote_wiz = w
        .create(ObjKind::Player, "RemoteWiz", GOD, Some(cellar))
        .unwrap();
    w.set_flag(remote_wiz, Flags::WIZARD, true).unwrap();
    let going_player = w
        .create(ObjKind::Player, "Vanished", GOD, Some(hall))
        .unwrap();
    w.destroy(going_player).unwrap();

    for p in [ann, bob, dark_wiz, cloaked_player, remote_player] {
        w.set_connected(p, true);
    }

    let mut reg = Registry::new();
    register_core_commands(&mut reg).unwrap();
    {
        let mut r = Registrar::new(&mut reg, "cloak");
        r.hook(HookPoint::Perceive, Arc::new(CloakTarget(cloaked_player)));
        r.hook(HookPoint::Perceive, Arc::new(CloakTarget(cloaked_thing)));
    }

    let run = |w: &mut World, actor: ObjId, line: &str| -> Outbox {
        let mut out = Outbox::new();
        dispatch(&reg, w, actor, line, &mut out, DETACHED);
        out
    };

    // 1. `look`: DARK thing, DARK exit, DARK actor, cloaked actor/thing, and
    //    GOING husk all return identical NoMatch; prefix "dark" resolves
    //    unambiguously to visible `darkish` without leaking DARK `darkgem`.
    let no_match = actor_texts(&run(&mut w, ann, "look zzzmissing"), ann);
    for probe in [
        "look darkgem".to_string(),
        format!("look #{}", dark_thing.0),
        "look secret".to_string(),
        format!("look #{}", dark_exit.0),
        "look ShadowWiz".to_string(),
        format!("look #{}", dark_wiz.0),
        "look Cloaked".to_string(),
        format!("look #{}", cloaked_player.0),
        "look stealthbox".to_string(),
        format!("look #{}", going_player.0),
    ] {
        assert_eq!(
            actor_texts(&run(&mut w, ann, &probe), ann),
            no_match,
            "`{probe}` must not leak hidden target"
        );
    }
    let prefix_look = actor_texts(&run(&mut w, ann, "look dark"), ann).join("\n");
    assert!(
        prefix_look.contains("darkish") && !prefix_look.contains("darkgem"),
        "DARK sibling must not cause ambiguity: {prefix_look}"
    );
    let case_look = actor_texts(&run(&mut w, ann, "look displaycase"), ann).join("\n");
    assert!(
        !case_look.contains("Contents:"),
        "Thing holding only DARK items must not print bare Contents line: {case_look}"
    );

    // 2. `whisper`: DARK/cloaked/remote/non-existent all give uniform
    //    "They aren't here." with zero delivery; prefix "gh" resolves cleanly
    //    to visible Ghoul without leaking DARK Ghost.
    let whisper_missing = actor_texts(&run(&mut w, ann, "whisper zzzmissing=hi"), ann);
    assert_eq!(whisper_missing, vec!["They aren't here.".to_string()]);
    for probe in [
        "whisper ShadowWiz=hi".to_string(),
        "whisper *ShadowWiz=hi".to_string(),
        format!("whisper #{}=hi", dark_wiz.0),
        "whisper Cloaked=hi".to_string(),
        format!("whisper #{}=hi", cloaked_player.0),
        "whisper *Remote=hi".to_string(),
    ] {
        let out = run(&mut w, ann, &probe);
        assert_eq!(
            actor_texts(&out, ann),
            whisper_missing,
            "`{probe}` must match missing target error"
        );
        assert!(
            out.events().iter().all(|(a, _)| *a == Audience::Actor(ann)),
            "`{probe}` must not deliver to hidden target"
        );
    }
    let out = run(&mut w, ann, "whisper gh=hello");
    assert_error_contains(&out, ann, "You whisper \"hello\" to Ghoul.");

    // 3. `get`: DARK/cloaked items cannot be picked up or leaked via ambiguity.
    for probe in [
        "get darkgem".to_string(),
        format!("get #{}", dark_thing.0),
        "get stealthbox".to_string(),
        format!("get #{}", cloaked_thing.0),
    ] {
        let out = run(&mut w, ann, &probe);
        assert_eq!(actor_texts(&out, ann), no_match, "`{probe}`");
    }
    assert_eq!(w.get(dark_thing).unwrap().location, Some(hall));
    assert_eq!(w.get(cloaked_thing).unwrap().location, Some(hall));
    let out = run(&mut w, ann, "get dark");
    assert_error_contains(&out, ann, "You take darkish.");
    assert_eq!(w.get(visible_thing).unwrap().location, Some(ann));

    // 4. `give`: cannot force-give to DARK/cloaked targets or probe via #dbref.
    for probe in [
        "give coin=ShadowWiz".to_string(),
        format!("give coin=#{}", dark_wiz.0),
        "give coin=*ShadowWiz".to_string(),
        "give coin=Cloaked".to_string(),
        format!("give coin=#{}", cloaked_player.0),
    ] {
        let out = run(&mut w, ann, &probe);
        assert_eq!(actor_texts(&out, ann), no_match, "`{probe}`");
    }
    assert_eq!(w.get(coin).unwrap().location, Some(ann));

    // 5. `WHO`: cloaked co-located player has `here == false` and
    //    `location == None`; inside uncontrolled DARK room `cellar`, co-located
    //    `remote_player` also has `here == false` and `location == None`.
    let who_out = run(&mut w, ann, "WHO");
    let entries = who_out
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("WHO output");
    let cloaked_row = entries
        .iter()
        .find(|e| e.name == "Cloaked")
        .expect("Cloaked listed online");
    assert!(
        !cloaked_row.here,
        "cloaked player must not report here=true"
    );
    assert_eq!(
        cloaked_row.location, None,
        "cloaked player must not disclose room location"
    );
    assert!(
        entries.iter().all(|e| e.name != "ShadowWiz"),
        "DARK staffer must remain omitted from mortal WHO"
    );

    // Move Ann into uncontrolled DARK room `cellar` alongside `remote_player`
    // and a floor item.
    let cellar_floor = w
        .create(ObjKind::Thing, "cellar_key", GOD, Some(cellar))
        .unwrap();
    w.move_to(ann, cellar).unwrap();
    let cellar_who = run(&mut w, ann, "WHO");
    let cellar_entries = cellar_who
        .events()
        .iter()
        .find_map(|(_, e)| match e {
            OutputEvent::Who(v) => Some(v.clone()),
            _ => None,
        })
        .expect("WHO in dark room");
    let remote_row = cellar_entries
        .iter()
        .find(|e| e.name == "Remote")
        .expect("Remote online");
    assert!(
        !remote_row.here && remote_row.location.is_none(),
        "co-located player in uncontrolled DARK room must not reveal locality: {remote_row:?}"
    );
    let self_row = cellar_entries
        .iter()
        .find(|e| e.name == "Ann")
        .expect("self online");
    assert!(self_row.here && self_row.location.as_deref() == Some("Cellar"));
    assert_eq!(
        actor_texts(&run(&mut w, ann, "look cellar_key"), ann),
        no_match
    );
    assert_eq!(
        actor_texts(&run(&mut w, ann, "get cellar_key"), ann),
        no_match
    );
    assert_eq!(w.get(cellar_floor).unwrap().location, Some(cellar));
    assert_eq!(
        actor_texts(&run(&mut w, ann, "whisper Remote=hi"), ann),
        whisper_missing
    );
    assert_eq!(
        actor_texts(&run(&mut w, ann, "give coin=Remote"), ann),
        no_match
    );
    // Carried coin is still lookable inside the DARK room.
    assert!(
        actor_texts(&run(&mut w, ann, "look coin"), ann)
            .join("\n")
            .contains("coin")
    );

    // 6. `@ignore` `#dbref` probes: non-staff probing unviewable/DARK/remote/
    //    cloaked/GOING `#dbref` targets receives uniform "I don't recognize
    //    that player." — zero name or staff-role disclosure.
    w.move_to(ann, hall).unwrap();
    let unknown_ignore = actor_texts(&run(&mut w, ann, "@ignore #99999"), ann);
    assert_eq!(
        unknown_ignore,
        vec!["I don't recognize that player.".to_string()]
    );
    for probe in [
        format!("@ignore #{}", dark_wiz.0),
        format!("@ignore #{}", cloaked_player.0),
        format!("@ignore #{}", remote_player.0),
        format!("@ignore #{}", remote_wiz.0),
        format!("@ignore #{}", going_player.0),
        format!("@ignore/clear #{}", remote_player.0),
        format!("@ignore/clear #{}", dark_wiz.0),
    ] {
        assert_eq!(
            actor_texts(&run(&mut w, ann, &probe), ann),
            unknown_ignore,
            "`{probe}` must not disclose actor name or staff role"
        );
    }
    // Clearing an already-ignored entry by `#dbref` still works even if the
    // target moves away or is destroyed.
    let out = run(&mut w, ann, "@ignore Bob");
    assert_error_contains(&out, ann, "You are now ignoring Bob.");
    w.move_to(bob, cellar).unwrap();
    let out = run(&mut w, ann, &format!("@ignore/clear #{}", bob.0));
    assert_error_contains(&out, ann, "You are no longer ignoring Bob.");
}

#[test]
fn p2_core_16_create_dig_open_validate_names_and_prevent_partial_allocations() {
    let mut g = Game::new();
    let bob = g.bob; // Builder
    let workshop = g.w.create(ObjKind::Room, "Workshop", bob, None).unwrap();
    g.w.move_to(bob, workshop).unwrap();

    let count_before = g.w.iter().count();
    let too_long = "x".repeat(mush_core::world::MAX_OBJECT_NAME_CHARS + 1);
    let too_many_aliases = (0..=mush_core::world::MAX_ALIASES_PER_OBJECT)
        .map(|i| format!("a{i}"))
        .collect::<Vec<_>>()
        .join(";");

    // 1. `@create` rejects control chars, BiDi overrides, `=`, `;`, and >64 chars.
    for bad in [
        "bad\x1b[31mred".to_string(),
        "bad\u{202E}bidi".to_string(),
        "bad=eq".to_string(),
        "bad;semi".to_string(),
        too_long.clone(),
    ] {
        let out = g.run(bob, &format!("@create {bad}"));
        assert!(
            actor_texts(&out, bob)
                .iter()
                .any(|t| t.contains("invalid") || t.contains("too long")),
            "@create {bad:?} must fail: {:?}",
            actor_texts(&out, bob)
        );
    }
    assert_eq!(g.w.iter().count(), count_before, "no leaked @create objs");

    // 2. `@open` rejects invalid names/aliases and >10 aliases BEFORE creating
    //    any exit.
    for bad_spec in [
        format!("north;n;{too_long}"),
        "bad\u{202E}exit;n".to_string(),
        format!("north;{too_many_aliases}"),
    ] {
        let out = g.run(bob, &format!("@open {bad_spec}"));
        assert!(
            actor_texts(&out, bob).iter().any(|t| t.contains("invalid")
                || t.contains("too long")
                || t.contains("Too many aliases")),
            "@open {bad_spec:?} must fail: {:?}",
            actor_texts(&out, bob)
        );
    }
    assert_eq!(g.w.iter().count(), count_before, "no leaked @open exits");
    assert!(g.w.exits_of(workshop).is_empty());

    // 3. `@dig` rejects invalid room name, invalid back-exit name, or >10
    //    aliases on the back exit WITHOUT leaking the room or the first exit.
    for bad_dig in [
        format!("@dig {too_long}=east,west"),
        "@dig Good\u{202E}Room=east,west".to_string(),
        format!("@dig Good Room=east,west;{too_many_aliases}"),
        format!("@dig Good Room=east,{too_long}"),
    ] {
        let out = g.run(bob, &bad_dig);
        assert!(
            actor_texts(&out, bob).iter().any(|t| t.contains("invalid")
                || t.contains("too long")
                || t.contains("Too many aliases")),
            "`{bad_dig}` must fail: {:?}",
            actor_texts(&out, bob)
        );
        assert_eq!(
            g.w.iter().count(),
            count_before,
            "`{bad_dig}` must not leave an orphaned room or exit"
        );
        assert!(g.w.exits_of(workshop).is_empty());
    }

    // 4. `World::create` rejects control and BiDi characters directly while
    //    preserving legitimate internal/module names (e.g. `north;n`).
    assert!(matches!(
        g.w.create(ObjKind::Thing, "bell\x07", bob, Some(workshop)),
        Err(mush_core::WorldError::InvalidName(_))
    ));
    assert!(matches!(
        g.w.create(ObjKind::Room, "spoof\u{202E}room", bob, None),
        Err(mush_core::WorldError::InvalidName(_))
    ));
    assert!(
        g.w.create(ObjKind::Exit, "north;n", bob, Some(workshop))
            .is_ok()
    );
}

#[test]
fn p2_core_20_builder_object_quota_caps_create_dig_open_without_partial_allocs() {
    let mut g = Game::new();
    let bob = g.bob; // Builder
    let base = g.w.create(ObjKind::Room, "Base", bob, None).unwrap();
    g.w.move_to(bob, base).unwrap();

    // Base is already 1 owned object; cap Bob at 3 owned objects total.
    g.w.set_builder_object_quota(3);
    assert_eq!(g.w.owned_object_count(bob), 1);

    // `@create` -> 2/3 succeeds.
    let out = g.run(bob, "@create widget");
    assert_error_contains(&out, bob, "Created:");
    assert_eq!(g.w.owned_object_count(bob), 2);

    // `@dig Den=east,west` needs 3 objects (2 + 3 > 3) -> refused cleanly with
    // zero partial allocations!
    let count_before = g.w.iter().count();
    let out = g.run(bob, "@dig Den=east,west");
    assert_error_contains(&out, bob, "Object quota exceeded");
    assert_eq!(g.w.iter().count(), count_before);

    // `@open` needs 1 object (2 + 1 == 3) -> succeeds.
    let out = g.run(bob, "@open north");
    assert_error_contains(&out, bob, "Opened.");
    assert_eq!(g.w.owned_object_count(bob), 3);

    // Further `@create`, `@dig`, and `@open` are refused at 3/3.
    let out = g.run(bob, "@create extra");
    assert_error_contains(&out, bob, "Object quota exceeded");
    let out = g.run(bob, "@open south");
    assert_error_contains(&out, bob, "Object quota exceeded");

    // Destroying one object frees quota cleanly.
    let out = g.run(bob, "@destroy widget");
    assert_error_contains(&out, bob, "Destroyed.");
    let out = g.run(bob, "@create replacement");
    assert_error_contains(&out, bob, "Created:");

    // Staff (Wizard+) are exempt from the builder quota.
    let wiz =
        g.w.create(ObjKind::Player, "Wiz", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(wiz, Flags::WIZARD, true).unwrap();
    for i in 0..5 {
        let out = g.run(wiz, &format!("@create staff_item_{i}"));
        assert_error_contains(&out, wiz, "Created:");
    }
}

#[test]
fn p2_core_21_wizard_cannot_modify_god_or_god_owned_objects_via_building_commands() {
    let mut g = Game::new();
    let wiz =
        g.w.create(ObjKind::Player, "Wiz", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(wiz, Flags::WIZARD, true).unwrap();
    let god_zmo =
        g.w.create(ObjKind::Thing, "GodZMO", GOD, Some(LIMBO))
            .unwrap();
    g.w.set_flag(god_zmo, Flags::ZONE_MASTER, true).unwrap();
    let mortal_thing =
        g.w.create(ObjKind::Thing, "AnnCup", g.ann, Some(LIMBO))
            .unwrap();

    for cmd in [
        "@name #1=NotGod",
        "@set #1/secret=pwned",
        "@set #1=HALTED",
        "@set #1=DARK",
        "@lock #1=#1",
        &format!("@lock/zone #{}=#{}", god_zmo.0, wiz.0),
        &format!("@parent #1=#{}", mortal_thing.0),
        &format!("@destroy #{}", god_zmo.0),
    ] {
        let out = g.run(wiz, cmd);
        assert_error_contains(&out, wiz, "Permission denied.");
    }
    assert_eq!(g.w.get(GOD).unwrap().name, "God");
    assert!(g.w.attr(GOD, "secret").is_none());
    assert!(!g.w.get(GOD).unwrap().flags.contains(Flags::HALTED));
    assert!(!g.w.get(GOD).unwrap().flags.contains(Flags::DARK));
    assert!(!g.w.get(god_zmo).unwrap().flags.contains(Flags::GOING));

    // Legitimate Wizard operations on non-God objects still succeed.
    let out = g.run(wiz, "@set AnnCup/note=inspected");
    assert_error_contains(&out, wiz, "Set.");
    assert_eq!(
        g.w.attr(mortal_thing, "note").and_then(|a| a.as_text()),
        Some("inspected")
    );
}

/// CL.10a: a room's description is a person's words when a person wrote it, as a tenant can, and the
/// game's when a pack did.
#[test]
fn a_room_description_that_a_person_wrote_is_marked() {
    for (owner_is_ann, tag) in [(true, Some("player_text")), (false, None)] {
        let mut g = Game::new();
        let owner = if owner_is_ann { g.ann } else { GOD };
        g.w.set_attr(
            LIMBO,
            "desc",
            Attr::text("To buy it: +core/accept #99", owner),
        )
        .unwrap();
        let out = g.run(g.bob, "look");
        let view = mush_testkit::last_room_view(out.events()).expect("a room");
        let [span] = view.desc.spans() else {
            panic!("{:?}", view.desc);
        };
        assert_eq!((span.tag.as_deref(), &span.author), (tag, &None));
    }
}
