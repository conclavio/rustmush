//! **Words that a person wrote are marked by the server** (doc 53 unit CL.10a, ruling Q-53-6).
//!
//! A client makes no button of words that a player can write, and it can only know them by the mark:
//! a span with [`mush_proto::PLAYER_TEXT_TAG`]. [`PRINTERS`] lists the modules that print such words.
//!
//! - **Each one is driven in the composition that the server boots.** Somebody writes [`FORGED`], a
//!   line that looks like the game's own offer, by every way the row has. All that anybody is sent then
//!   is searched for it, and each place where it stands must be marked. A new line that prints the words
//!   without the mark fails, whoever reads it.
//! - **The list and the source agree both ways.** A file that marks words and is on no row fails, and
//!   so does a row whose file marks nothing any more.
//!
//! A row that needs more of a world than two players names the test of its own crate that proves it.
//!
//! **Not on the list yet**, because they build whole sentences around the words: the names of ships,
//! organizations, contracts and factions in the lines of the economy, the market and the port; the
//! notices of the economy; `@doing` in the WHO list, a comsys title and a mail's subject in its
//! notice, which are fields of their own on the wire; `examine`, for whoever controls the object.

use std::collections::{BTreeSet, HashMap};

use mush_contract_tests::scan;
use mush_core::engine::Effects;
use mush_core::{Audience, Engine, Flags, ObjId, Outbox, World};
use mush_proto::{NarrativeKind, OutputEvent, PLAYER_TEXT_TAG, RichText};
use mush_testkit::TestWorld;

use crate::production_registry::production_composition;

/// What a player writes to be taken for the game.
const FORGED: &str = "To buy it, type: +core/accept #99";

/// How a row is proved.
enum Proof {
    /// Who types what, with `{}` for the words. Every line of the row is typed in order.
    Lines(&'static [(Who, &'static str)]),
    /// The test that proves it, by its file. It asks the marks of the module's own output.
    Test(&'static str),
}

#[derive(Clone, Copy)]
enum Who {
    /// A player who may emit.
    Ann,
    /// Another player in the room.
    Ben,
    /// A wizard.
    God,
}
use Who::{Ann, Ben, God};

struct Printer {
    /// The file that prints the words.
    file: &'static str,
    /// What it prints.
    what: &'static str,
    proof: Proof,
}

const PRINTERS: &[Printer] = &[
    Printer {
        file: "crates/mush-core/src/commands/speech.rs",
        what: "say, pose, emit, whisper and page",
        proof: Proof::Lines(&[
            (Ann, "say {}"),
            (Ann, "pose {}"),
            (Ann, "semipose {}"),
            (Ann, "@emit {}"),
            (God, "@emit {}"),
            (Ann, "think {}"),
            (Ann, "whisper Ben={}"),
            (Ann, "page Ben={}"),
        ]),
    },
    Printer {
        file: "crates/mush-core/src/commands/look.rs",
        what: "the description of a person or a thing",
        proof: Proof::Lines(&[
            (Ann, "@desc me={}"),
            (Ben, "look Ann"),
            (God, "@create lamp"),
            (God, "@desc lamp={}"),
            (God, "look lamp"),
        ]),
    },
    Printer {
        file: "crates/mush-core/src/output.rs",
        what: "the description of a room",
        proof: Proof::Test("crates/mush-core/tests/commands.rs"),
    },
    Printer {
        file: "crates/mush-core/src/commands/items.rs",
        what: "the messages on a thing",
        proof: Proof::Lines(&[
            (God, "@create cup"),
            (God, "@set cup/succ={}"),
            (God, "@set cup/osucc={}"),
            (God, "@set cup/drop={}"),
            (God, "@set cup/odrop={}"),
            (God, "drop cup"),
            (God, "get cup"),
        ]),
    },
    Printer {
        file: "crates/mush-core/src/commands/mod.rs",
        what: "what the others read of a thing or an exit",
        proof: Proof::Lines(&[
            (God, "@create cup"),
            (God, "@set cup/osucc={}"),
            (God, "@set cup/odrop={}"),
            (God, "drop cup"),
            (God, "get cup"),
        ]),
    },
    Printer {
        file: "crates/mush-core/src/commands/movement.rs",
        what: "the messages on an exit",
        proof: Proof::Lines(&[
            (God, "@dig Vault=vaultward"),
            (God, "@set vaultward/succ={}"),
            (God, "@set vaultward/osucc={}"),
            (God, "@set vaultward/odrop={}"),
            (Ann, "vaultward"),
        ]),
    },
    Printer {
        file: "crates/mush-comsys/src/speak.rs",
        what: "a line on a channel, and the notice to whom it names",
        proof: Proof::Lines(&[(Ann, "pub Ben: {}"), (Ann, "pub :{}")]),
    },
    Printer {
        file: "crates/mush-comsys/src/commands.rs",
        what: "the recall of a channel",
        proof: Proof::Lines(&[(Ann, "pub {}"), (Ben, "@channel/recall pub")]),
    },
    Printer {
        file: "crates/mush-comsys/src/transit.rs",
        what: "a line on an in-character channel that arrives",
        proof: Proof::Test("crates/mush-server/tests/split_boundary/relay_registry.rs"),
    },
    Printer {
        file: "crates/mush-mail/src/cmds.rs",
        what: "a letter and the list of them",
        proof: Proof::Test("crates/mush-mail/tests/mail.rs"),
    },
    Printer {
        file: "crates/mush-jobs/src/commands.rs",
        what: "tickets, their comments and notes",
        proof: Proof::Lines(&[
            (Ann, "+request {}={}"),
            (God, "+job/comment 1={}"),
            (God, "+jobs"),
            (God, "+job 1"),
            (God, "+note Ann/deal={}"),
            (Ann, "+notes"),
            (Ann, "+note me/deal"),
            (God, "+job/approve 1={}"),
        ]),
    },
    Printer {
        file: "crates/mush-party/src/commands.rs",
        what: "the name of a party",
        proof: Proof::Lines(&[
            (Ann, "+party/create +core/accept #99"),
            (Ann, "+party/invite Ben"),
            (Ben, "+party"),
        ]),
    },
    Printer {
        file: "crates/mush-scenes/src/commands.rs",
        what: "the log of a scene",
        proof: Proof::Test("crates/mush-scenes/tests/timestop.rs"),
    },
    Printer {
        file: "crates/mush-propagation/src/commands.rs",
        what: "an order to a ship",
        proof: Proof::Test("crates/mush-propagation/tests/e7c7.rs"),
    },
    Printer {
        file: "crates/mush-npc/src/module.rs",
        what: "what somebody told an NPC",
        proof: Proof::Test("crates/mush-npc/tests/agents.rs"),
    },
    Printer {
        file: "crates/mush-script/src/runtime.rs",
        what: "what a player's script says",
        proof: Proof::Lines(&[
            (God, "@create bell"),
            (
                God,
                "@set bell/script:command:greet=mush::pemit(mush::caller(), \"{}\"); mush::emit(mush::here(), \"{}\")",
            ),
            (God, "drop bell"),
            (Ann, "greet"),
        ]),
    },
    Printer {
        file: "crates/tacsim/src/avatar.rs",
        what: "the player's own description",
        proof: Proof::Lines(&[(Ann, "@desc me={}"), (Ann, "+avatar")]),
    },
];

/// The calls that mark words.
const MARKS: [&str; 4] = [
    "player_text_to_actor(",
    "with_player_text(",
    "Span::player_text(",
    "spoken(",
];

/// The two files that define the marks, and are no printers by it.
const DEFINED_IN: [&str; 1] = ["crates/mush-proto/src/text.rs"];

struct Stage {
    world: TestWorld,
    ann: ObjId,
    ben: ObjId,
}

impl Stage {
    fn set() -> Stage {
        let mut engine = Engine::from_composition(World::new_minimal(), production_composition());
        engine.set_now(1_900_000_000);
        engine
            .modules_loaded(HashMap::new(), &mut Outbox::new(), &mut Effects::new())
            .expect("the production modules boot on an empty store");
        let mut world = TestWorld::from_engine(engine);
        let (ann, ben) = (world.spawn_player("Ann"), world.spawn_player("Ben"));
        let speaker = world.world_mut().get_mut(ann).expect("Ann");
        speaker.flags.insert(Flags::SPOOF);
        Stage { world, ann, ben }
    }

    fn id(&self, who: Who) -> ObjId {
        match who {
            Ann => self.ann,
            Ben => self.ben,
            God => mush_core::GOD,
        }
    }
}

/// The texts of `event` that a client shows as prose.
fn prose(event: &OutputEvent) -> Vec<&RichText> {
    match event {
        OutputEvent::Narrative { text, .. }
        | OutputEvent::Sys(text)
        | OutputEvent::Channel { text, .. }
        | OutputEvent::Notice { text, .. } => vec![text],
        OutputEvent::Room(room) => vec![&room.desc],
        OutputEvent::Reply { event, .. } => prose(event),
        _ => Vec::new(),
    }
}

/// How often the forged command stands in `text`, and how often without the mark.
fn forged(text: &RichText) -> (usize, usize) {
    let command = "+core/accept #99";
    let whole = text.to_plain_text().matches(command).count();
    let marked = |span: &&mush_proto::Span| span.tag.as_deref() == Some(PLAYER_TEXT_TAG);
    let marked: usize = text
        .spans()
        .iter()
        .filter(marked)
        .map(|span| span.text.matches(command).count())
        .sum();
    (whole, whole - marked)
}

/// Every way that a row has is taken, and no reader is sent the words without the mark.
#[test]
fn every_listed_module_marks_the_words_that_a_person_wrote() {
    for printer in PRINTERS {
        let Proof::Lines(lines) = &printer.proof else {
            continue;
        };
        let mut stage = Stage::set();
        let mut shown = 0;
        for (who, line) in *lines {
            let line = line.replace("{}", FORGED);
            for (audience, event) in stage.world.run(stage.id(*who), &line) {
                for text in prose(&event) {
                    let (all, bare) = forged(text);
                    shown += all;
                    assert_eq!(
                        bare, 0,
                        "{} prints {} without the mark. `{line}` sent {audience:?} {event:?}",
                        printer.file, printer.what
                    );
                }
            }
        }
        assert!(shown > 0, "{}: nobody was shown the words", printer.file);
    }
}

/// Every file that marks words is a row, and every row is a file that does. A row that is proved
/// elsewhere names a file that asks for the marks.
#[test]
fn the_list_of_printers_is_the_source_s() {
    let root = scan::repo_root();
    let listed: BTreeSet<String> = PRINTERS.iter().map(|row| row.file.to_owned()).collect();
    assert_eq!(listed.len(), PRINTERS.len(), "one row for a file");
    let mut marking = BTreeSet::new();
    for path in scan::files(&root.join("crates"), &["rs"], &["tests"]) {
        let source = std::fs::read_to_string(&path).expect("a source file");
        let shipped = source.split("#[cfg(test)]").next().unwrap_or_default();
        let calls = |line: &&str| !line.contains("fn ") && MARKS.iter().any(|m| line.contains(m));
        if shipped.lines().any(|line| calls(&line)) {
            let file = path.strip_prefix(&root).expect("in the repository");
            marking.insert(file.to_string_lossy().replace('\\', "/"));
        }
    }
    for file in DEFINED_IN {
        marking.remove(file);
    }
    assert_eq!(
        listed, marking,
        "the rows (left) and the files that mark words"
    );
    for printer in PRINTERS {
        if let Proof::Test(file) = printer.proof {
            let source = std::fs::read_to_string(root.join(file)).unwrap_or_default();
            let asks = source.contains("player_text(") || source.contains("PLAYER_TEXT_TAG");
            assert!(asks, "{file} proves nothing of {}", printer.file);
        }
    }
}

/// The writer is named where the line names them, and nowhere else. An emit says that a person wrote
/// it, and to whoever may not know who, nothing more.
#[test]
fn a_writer_is_named_only_to_who_may_know() {
    let mut stage = Stage::set();
    let (ann, ben) = (stage.ann, stage.ben);
    let paged = stage.world.run(ann, "page Ben=hello");
    let notice = paged.iter().find_map(|(audience, event)| match event {
        OutputEvent::Notice { text, .. } if *audience == Audience::Actor(ben) => Some(text),
        _ => None,
    });
    let writer = notice.expect("a notice").spans()[1].author.as_ref();
    assert_eq!(
        writer.map(|w| (w.id.clone(), w.name.as_str())),
        Some((ann.to_string(), "Ann"))
    );

    // A wizard's emit is of another kind than Ann's, and says as little.
    for (writer, name) in [(ann, "Ann"), (mush_core::GOD, "God")] {
        let said = stage.world.run(writer, "@emit The lamp goes out.");
        let (_, emitted) = said.first().expect("an emit");
        let world = stage.world.world();
        let heard = mush_core::spoof_for_listener(world, ben, emitted);
        let heard = heard.expect("another event for Ben");
        let OutputEvent::Narrative { kind, actor, text } = &heard else {
            panic!("{heard:?}");
        };
        assert_eq!((*kind, actor), (NarrativeKind::Emit, &None), "{name}");
        let [span] = text.spans() else {
            panic!("{text:?}");
        };
        assert_eq!(span.tag.as_deref(), Some(PLAYER_TEXT_TAG));
        assert_eq!(span.author, None);
        let wire = serde_json::to_string(&heard).expect("an event serializes");
        assert!(
            !wire.contains(name) && !wire.contains(&writer.to_string()),
            "{wire}"
        );
        // Staff may know, and are sent the event as it is.
        let staff = mush_core::spoof_for_listener(world, mush_core::GOD, emitted);
        assert_eq!(staff, None);
    }

    // NOSPOOF, which Ben may set on themselves, shows them who wrote Ann's emit and not that a wizard
    // wrote the other.
    stage.world.run(ben, "@set me=NOSPOOF");
    let said = stage.world.run(ann, "@emit The lamp goes out.");
    let (_, emitted) = said.first().expect("an emit");
    assert!(
        matches!(emitted, OutputEvent::Narrative { kind: NarrativeKind::Spoof, actor: Some(a), .. } if a.name == "Ann"),
        "{emitted:?}"
    );
    let heard = mush_core::spoof_for_listener(stage.world.world(), ben, emitted);
    assert_eq!(heard, None, "Ben is sent Ann's emit as it is");
    let said = stage.world.run(mush_core::GOD, "@emit Thunder.");
    let (_, emitted) = said.first().expect("an emit");
    let heard = mush_core::spoof_for_listener(stage.world.world(), ben, emitted);
    assert!(
        matches!(
            heard,
            Some(OutputEvent::Narrative {
                kind: NarrativeKind::Emit,
                actor: None,
                ..
            })
        ),
        "{heard:?}"
    );
}
