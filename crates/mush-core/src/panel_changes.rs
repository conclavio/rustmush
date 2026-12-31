//! **`panel.changed`: how a client learns that it should ask again** (doc 53, unit CL.19a).
//!
//! A panel feed is asked for and never pushed, so a client cannot know that what it shows is old.
//! This service counts, for each player who is on, how often each section of a feed changed for
//! them. Once a second it sends the counts to every player with a new one. The frame holds no
//! data. The rules for a client are in `docs/interface/08-panel-feeds.md`.
//!
//! A module registers a section by name with
//! [`Registrar::panel_section`](crate::module::Registrar::panel_section), as `port.fleet/hulls`,
//! and keeps the [`PanelSectionHandle`]. The rules for its marks:
//!
//! - **Mark where the record is written, after the write went in, and in the same step.** The
//!   world answers no query before a step and its write are done, so a client that asks at once on
//!   the hint reads the new record. A mark for work that is only queued comes too early: put it
//!   where the work lands.
//! - **A hint is itself a fact.** Mark only for a reader whom the section's own rule lets read the
//!   row. Do not mark in a command that refuses, or its target learns that somebody tried.
//! - **A mark is never taken back.** When the write behind it fails after all, the reader asks once
//!   for nothing.
//! - **A mark for somebody who is not on does nothing,** so a writer need not look first.
//!
//! The header of an answer carries [`revision`] for each section in it, and [`started_utc`], both
//! read from the world that the sections are read from.
//!
//! The counts belong to the character, whatever the number of their connections. A player whose
//! link dropped is still on, so their counts go on, and the session keeps the newest frame for
//! the resume. Every new connection brings a frame: it tells a second client where the counts
//! stand, and it replaces one that was lost while a gateway was away. Nothing is persisted:
//! `started_utc` tells a client that the counts began again.

use std::collections::{BTreeMap, BTreeSet, HashMap};
use std::sync::Arc;
use std::time::Duration;

use mush_proto::{OutputEvent, PanelFrameKind, SmolStr};
use serde_json::json;

use crate::cmd::{Ctx, Registry};
use crate::module::{ModError, Registrar, SceneId, TickCadence, duration_ms};
use crate::obj::ObjId;
use crate::output::{Audience, DeliveryClass, Outbox};
use crate::world::World;

/// The pushed feed that says which sections changed.
pub const PANEL_CHANGED_FEED: &str = "panel.changed";

/// The tick that sends the frames, and how often it runs (provisional).
const TICK: &str = "panel_changes";
const TICK_PERIOD: Duration = Duration::from_secs(1);
/// How often every section is told again while a skip of the clock runs, real seconds (provisional).
/// A client asks for everything on its screen then. A player gets a passage once in two seconds after
/// the first eight, so this leaves them five each time. A screen commonly shows one or two.
const SKIP_PERIOD_SECS: i64 = 10;

/// One registered section of a panel feed: it counts the section's changes for a reader, and reads
/// the count back.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PanelSectionHandle {
    section: SmolStr,
}

impl PanelSectionHandle {
    pub(crate) fn new(section: SmolStr) -> Self {
        Self { section }
    }

    /// Say that this section changed for `reader`. See the module's rules.
    pub fn mark(&self, w: &mut World, reader: ObjId) {
        let changes = &mut w.panel_changes;
        let counts = changes.readers.get_mut(&reader);
        if let Some(counts) = counts.filter(|counts| !counts.left) {
            *counts.revisions.entry(self.section.clone()).or_default() += 1;
            changes.due.insert(reader);
            // What changed can be an offer of theirs.
            w.panel_offers.look(reader);
        }
    }

    /// [`revision`] of this section.
    #[must_use]
    pub fn revision(&self, w: &World, reader: ObjId) -> u64 {
        revision(w, reader, &self.section)
    }
}

/// Say that every section changed, to everybody who is on: the clock is not where their client counted
/// it to be, so every time that it shows is wrong. It tells nobody of any row.
pub(crate) fn mark_all(w: &mut World, reg: &Registry) {
    w.panel_changes.all_marked_utc = w.now();
    let readers: Vec<ObjId> = w.panel_changes.readers.keys().copied().collect();
    for (section, _) in reg.panel_sections() {
        let section = PanelSectionHandle::new(section.clone());
        for reader in &readers {
            section.mark(w, *reader);
        }
    }
}

/// [`mark_all`] while a skip runs, if the last time is [`SKIP_PERIOD_SECS`] ago.
pub(crate) fn mark_all_in_skip(w: &mut World, reg: &Registry) {
    if w.now().saturating_sub(w.panel_changes.all_marked_utc) >= SKIP_PERIOD_SECS {
        mark_all(w, reg);
    }
}

/// The number of `section` for `reader` now, which the next frame will carry: 0 when nothing
/// changed since the count began, when nobody counts for them, and always for a section that no
/// module registers.
#[must_use]
pub fn revision(w: &World, reader: ObjId, section: &str) -> u64 {
    w.panel_changes
        .readers
        .get(&reader)
        .and_then(|counts| counts.revisions.get(section))
        .copied()
        .unwrap_or(0)
}

/// When the count for `reader` began, as every frame says, or `None` when nobody counts for them.
#[must_use]
pub fn started_utc(w: &World, reader: ObjId) -> Option<i64> {
    let counts = w.panel_changes.readers.get(&reader)?;
    (!counts.left).then_some(counts.started_utc)
}

/// The counts of every player who is on. The [`World`] holds them, because a mark and a query
/// both hold the world and nothing else in common.
#[derive(Clone, Debug, Default)]
pub(crate) struct PanelChanges {
    readers: HashMap<ObjId, Counts>,
    /// Who [`send_due`] looks at next: a reader with a new mark, one with a new connection, one
    /// who left.
    due: BTreeSet<ObjId>,
    /// When it last looked at somebody, in Unix seconds.
    looked_utc: i64,
    /// When [`mark_all`] last ran, in Unix seconds.
    all_marked_utc: i64,
}

#[derive(Clone, Debug)]
struct Counts {
    started_utc: i64,
    revisions: BTreeMap<SmolStr, u64>,
    /// The reader is not on any more. A change of theirs is not marked from then on, so these
    /// numbers cannot go on when they are back.
    left: bool,
}

impl Counts {
    fn from(started_utc: i64) -> Self {
        Self {
            started_utc,
            revisions: BTreeMap::new(),
            left: false,
        }
    }
}

impl PanelChanges {
    /// `reader` has a new connection. They get a frame even before the first mark: what their
    /// client still holds from an earlier visit, or from before a restart, is old. Their counts go
    /// on if they were on already. If they had left, the count begins again, and at another second
    /// than the old one.
    pub(crate) fn arrive(&mut self, reader: ObjId, now: i64) {
        let counts = self
            .readers
            .entry(reader)
            .or_insert_with(|| Counts::from(now));
        if counts.left {
            *counts = Counts::from(now.max(counts.started_utc.saturating_add(1)));
        }
        self.due.insert(reader);
    }

    /// `reader` left. The tick forgets them, unless they are back by then.
    pub(crate) fn leave(&mut self, reader: ObjId) {
        if let Some(counts) = self.readers.get_mut(&reader) {
            counts.left = true;
        }
        self.due.insert(reader);
    }

    /// Forget a reader who left. Their counts stay until the clock has passed `started_utc`, so
    /// that no later count of theirs can begin at the same second and be taken for this one.
    fn forget(&mut self, reader: ObjId, now: i64) {
        if self
            .readers
            .get(&reader)
            .is_some_and(|counts| counts.started_utc >= now)
        {
            self.due.insert(reader);
        } else {
            self.readers.remove(&reader);
        }
    }
}

/// Register the feed and its tick as core's own. The server's boot calls it once.
///
/// # Errors
///
/// The registrar's, for a feed name that is already taken.
pub fn register(reg: &mut Registry) -> Result<(), ModError> {
    let mut core = Registrar::new(reg, "core");
    // Push only, so the handle is dropped: a subscribe gets the engine's "subscribed" line.
    drop(core.panel_feed(PANEL_CHANGED_FEED)?);
    core.tick(
        TICK,
        TickCadence::Coarse(TICK_PERIOD),
        Arc::new(|ctx: &mut Ctx<'_>, _: &str, _: Option<SceneId>| {
            send_due(ctx.w, ctx.reg, ctx.out)
        }),
    )
}

/// When [`send_due`] is wanted next, in Unix milliseconds: a second after the last time, and never
/// while nobody is due. The world loop asks while the world's clock is frozen, because no tick runs
/// then and players still act.
#[must_use]
pub fn next_due_unix_ms(w: &World) -> Option<i64> {
    let changes = &w.panel_changes;
    (!changes.due.is_empty()).then(|| {
        let looked_ms = changes.looked_utc.saturating_mul(1_000);
        looked_ms.saturating_add(duration_ms(TICK_PERIOD))
    })
}

/// One frame for each reader who is due, and once a second at most, whoever calls. With nobody due
/// it reads one empty set.
pub fn send_due(w: &mut World, reg: &Registry, out: &mut Outbox) {
    let now = w.now();
    if next_due_unix_ms(w).is_none_or(|due| due > now.saturating_mul(1_000)) {
        return;
    }
    w.panel_changes.looked_utc = now;
    // Where no module counts a section, there is nothing to ask again for.
    let counting = !reg.panel_sections().is_empty();
    for reader in std::mem::take(&mut w.panel_changes.due) {
        if !w.is_connected(reader) {
            w.panel_changes.forget(reader, now);
            continue;
        }
        let Some(counts) = w.panel_changes.readers.get(&reader) else {
            continue;
        };
        if !counting {
            continue;
        }
        let data = json!({
            "schema": { "id": PANEL_CHANGED_FEED, "version": 1, "retain": "latest" },
            "started_utc": counts.started_utc,
            "revisions": counts.revisions,
        });
        // `BestEffort`: the tick can share its step with another tick's write. A frame that waited
        // for that write would be lost with it, and the reader would never hear of the change.
        out.push_classified(
            DeliveryClass::BestEffort,
            Audience::Actor(reader),
            OutputEvent::Panel {
                feed: SmolStr::new_static(PANEL_CHANGED_FEED),
                kind: PanelFrameKind::Keyframe,
                data,
            },
        );
    }
}

#[cfg(test)]
mod tests {
    use serde_json::Value;

    use super::*;
    use crate::cmd::CommandSpec;
    use crate::engine::{DisconnectKind, Effects, Engine, Inbound};
    use crate::module::{HookReadContext, QueryHandler};
    use crate::obj::{GOD, LIMBO, ObjKind};
    use crate::output::{ConnId, DeliveryOutcome};
    use mush_proto::RichText;

    /// The second at which every rig starts.
    const START: i64 = 1_000;

    /// What the rig's section shows: one number for everybody.
    #[derive(Clone)]
    struct Record(i64);

    /// A feed that carries the record and the reader's own number of its section.
    struct RecordQuery(PanelSectionHandle);

    impl QueryHandler for RecordQuery {
        fn query(&self, w: &World, actor: ObjId, _: &Value) -> Result<OutputEvent, RichText> {
            Ok(OutputEvent::Panel {
                feed: "port.fleet".into(),
                kind: PanelFrameKind::Keyframe,
                data: json!({
                    "record": w.module_state::<Record>().map(|record| record.0),
                    "revision": self.0.revision(w, actor),
                }),
            })
        }

        fn query_with_context(
            &self,
            context: &HookReadContext<'_>,
            actor: ObjId,
            params: &Value,
        ) -> Result<OutputEvent, RichText> {
            self.query(context.world(), actor, params)
        }
    }

    type Act = fn(&mut Ctx<'_>) -> Result<(), crate::clock::WorldTimelineChangeError>;

    struct Rig {
        engine: Engine,
        now: i64,
        hulls: PanelSectionHandle,
        work: PanelSectionHandle,
        ann: ObjId,
        ben: ObjId,
    }

    impl Rig {
        /// A world with two sections and two players, of whom nobody is on.
        fn new() -> Rig {
            let mut registry = Registry::new();
            register(&mut registry).unwrap();
            let mut toy = Registrar::new(&mut registry, "toy");
            let hulls = toy.panel_section("port.fleet/hulls").unwrap();
            let work = toy.panel_section("port.jobs/work").unwrap();
            let marked = hulls.clone();
            toy.command(
                CommandSpec {
                    name: "+put".into(),
                    ..CommandSpec::default()
                },
                Arc::new(move |ctx: &mut Ctx<'_>| {
                    let reader = ctx.actor;
                    if let Some(record) = ctx.w.module_state_mut::<Record>() {
                        record.0 += 1;
                        marked.mark(ctx.w, reader);
                    }
                    Ok(())
                }),
            )
            .unwrap();
            toy.query_handler("port.fleet", Arc::new(RecordQuery(hulls.clone())))
                .unwrap();
            Rig::over(registry, hulls, work)
        }

        fn over(registry: Registry, hulls: PanelSectionHandle, work: PanelSectionHandle) -> Rig {
            let mut world = World::new_minimal();
            world.set_now(START);
            world.module_state_insert(Record(0));
            let mut player = |name| {
                world
                    .create(ObjKind::Player, name, GOD, Some(LIMBO))
                    .unwrap()
            };
            let (ann, ben) = (player("Ann"), player("Ben"));
            Rig {
                engine: Engine::with_modules(world, registry, Vec::new()).unwrap(),
                now: START,
                hulls,
                work,
                ann,
                ben,
            }
        }

        /// The same with both players on, and the frame that greets each one gone by.
        fn online() -> Rig {
            let mut rig = Rig::new();
            let (ann, ben) = (rig.ann, rig.ben);
            rig.connect(1, ann);
            rig.connect(2, ben);
            assert_eq!(rig.second().len(), 2, "one greeting each");
            rig
        }

        fn step(&mut self, msg: Inbound) -> Outbox {
            let mut out = Outbox::new();
            self.engine.step(msg, &mut out, &mut Effects::new());
            out
        }

        fn connect(&mut self, conn: ConnId, actor: ObjId) {
            self.step(Inbound::ConnUp {
                conn,
                actor,
                caps_structured: true,
                from_linkdead: false,
            });
        }

        fn disconnect(&mut self, conn: ConnId, actor: ObjId, reason: DisconnectKind) {
            self.step(Inbound::ConnDown {
                conn,
                actor,
                reason,
            });
        }

        fn mark(&mut self, section: &PanelSectionHandle, reader: ObjId) {
            section.mark(&mut self.engine.world, reader);
        }

        fn fire(&mut self) -> Outbox {
            let mut out = Outbox::new();
            self.engine.set_now(self.now);
            self.engine
                .fire_due(self.now * 1_000, &mut out, &mut Effects::new());
            out
        }

        /// One second goes by. The frames that it brought, and for whom.
        fn second(&mut self) -> Vec<(ObjId, Value)> {
            self.now += 1;
            frames(&self.fire())
        }

        /// What `actor` reads when they ask for the feed now.
        fn ask(&mut self, conn: ConnId, actor: ObjId) -> Value {
            let out = self.step(Inbound::Query {
                conn,
                actor,
                id: 7,
                name: "port.fleet".into(),
                args: json!({}),
            });
            let [(_, OutputEvent::Reply { event, .. })] = out.events() else {
                panic!("one reply: {:?}", out.events());
            };
            let OutputEvent::Panel { data, .. } = event.as_ref() else {
                panic!("a frame: {event:?}");
            };
            data.clone()
        }

        fn counted(&self) -> usize {
            self.engine.world.panel_changes.readers.len()
        }
    }

    fn frames(out: &Outbox) -> Vec<(ObjId, Value)> {
        out.events()
            .iter()
            .filter_map(|(audience, event)| match (audience, event) {
                (Audience::Actor(reader), OutputEvent::Panel { feed, kind, data })
                    if feed.as_str() == PANEL_CHANGED_FEED =>
                {
                    assert_eq!(
                        *kind,
                        PanelFrameKind::Keyframe,
                        "only a keyframe is retained"
                    );
                    Some((*reader, data.clone()))
                }
                _ => None,
            })
            .collect()
    }

    /// The whole frame. The marker is spelled out: it is what `mush-session` reads.
    fn frame(started_utc: i64, revisions: &Value) -> Value {
        json!({
            "schema": { "id": "panel.changed", "version": 1, "retain": "latest" },
            "started_utc": started_utc,
            "revisions": revisions,
        })
    }

    #[test]
    fn the_marks_of_one_second_give_one_frame_with_every_number() {
        let mut rig = Rig::online();
        let (hulls, work, ann) = (rig.hulls.clone(), rig.work.clone(), rig.ann);
        rig.mark(&hulls, ann);
        rig.mark(&work, ann);
        rig.mark(&hulls, ann);
        let both = json!({ "port.fleet/hulls": 2, "port.jobs/work": 1 });
        assert_eq!(rig.second(), [(ann, frame(START, &both))]);
        assert_eq!(rig.second(), [], "nothing new, so nothing is sent");
        // The next frame carries the old number of the other section too.
        rig.mark(&work, ann);
        let both = json!({ "port.fleet/hulls": 2, "port.jobs/work": 2 });
        assert_eq!(rig.second(), [(ann, frame(START, &both))]);
    }

    /// **A skip steps before the ticks of its second**, for the calendar as for everybody else, and
    /// however often the engine fires in one second. As it begins and ends, and after a change of the
    /// rate, every section is told to everybody who is on, for the times on their screens are wrong.
    #[test]
    fn a_skip_and_a_new_rate_ask_every_client_to_read_again() {
        #[derive(Clone, Default)]
        struct Seen(Vec<(i64, i64)>);
        let mut registry = Registry::new();
        register(&mut registry).unwrap();
        let mut toy = Registrar::new(&mut registry, "toy");
        let hulls = toy.panel_section("port.fleet/hulls").unwrap();
        let work = toy.panel_section("port.jobs/work").unwrap();
        toy.state(Seen::default());
        toy.tick(
            "look",
            TickCadence::Coarse(Duration::from_secs(1)),
            Arc::new(|ctx: &mut Ctx<'_>, _: &str, _: Option<SceneId>| {
                let calendar = ctx.w.game_clock().ic_unix(ctx.w.now());
                let clock = ctx.world_ic_now().at;
                if let Some(seen) = ctx.w.module_state_mut::<Seen>() {
                    seen.0.push((clock, calendar));
                }
            }),
        )
        .unwrap();
        for (name, act) in [
            (
                "+skip",
                (|ctx| ctx.start_world_time_skip(7_200).map(drop)) as Act,
            ),
            ("+stop", |ctx| ctx.stop_world_time_skip().map(drop)),
            ("+rate", |ctx| ctx.change_world_time_rate(24).map(drop)),
        ] {
            let spec = CommandSpec {
                name: name.into(),
                ..CommandSpec::default()
            };
            let handler = move |ctx: &mut Ctx<'_>| {
                act(ctx).map_err(|error| crate::cmd::CmdError::msg(error.to_string()))
            };
            toy.command(spec, Arc::new(handler)).unwrap();
        }
        let mut rig = Rig::over(registry, hulls.clone(), work);
        let (ann, ben) = (rig.ann, rig.ben);
        rig.connect(1, ann);
        rig.second();
        let seen = |rig: &Rig| rig.engine.world.module_state::<Seen>().unwrap().0.clone();
        let say = |rig: &mut Rig, line: &str| {
            let line = line.into();
            let (conn, actor) = (1, rig.ann);
            rig.step(Inbound::Cmd { conn, actor, line });
        };
        let every = |n: u64| json!({ "port.fleet/hulls": n, "port.jobs/work": n });

        say(&mut rig, "+skip");
        assert_eq!(rig.second(), [(ann, frame(START, &every(1)))], "it began");
        let _ = rig.fire();
        assert_eq!(rig.second(), [(ann, frame(START, &every(2)))], "it ended");
        assert_eq!(rig.second(), []);
        let hours: Vec<i64> = [1, 3_601, 7_201, 7_202].map(|ic| ic + START).into();
        let clocks: Vec<(i64, i64)> = hours.into_iter().map(|ic| (ic, ic)).collect();
        assert_eq!(seen(&rig), clocks, "the clock and the calendar");

        say(&mut rig, "+skip");
        let _ = rig.second();
        say(&mut rig, "+stop");
        assert_eq!(rig.second(), [(ann, frame(START, &every(4)))]);
        say(&mut rig, "+rate");
        assert_eq!(rig.second(), [(ann, frame(START, &every(5)))]);
        assert_eq!(hulls.revision(&rig.engine.world, ben), 0, "who is not on");
        let clocks = seen(&rig);
        assert!(clocks.is_sorted(), "{clocks:?}");
    }

    /// **A client's clock follows a skip**: it reads again with each frame, and what it holds is never
    /// more than [`SKIP_PERIOD_SECS`] steps old.
    #[test]
    fn a_client_follows_the_clock_while_a_skip_runs() {
        const STEPS: i64 = 34;
        let mut rig = Rig::online();
        let ann = rig.ann;
        let mut timeline = rig.engine.world.world_timeline().clone();
        timeline
            .start_skip(START + 1, STEPS * crate::clock::SKIP_IC_SECS_PER_STEP)
            .unwrap();
        rig.engine.world.set_world_timeline(timeline);
        mark_all(&mut rig.engine.world, &rig.engine.registry);
        let mut held = START;
        let mut asked = 0;
        for second in 1..=STEPS {
            let told = rig.second().iter().any(|(reader, _)| *reader == ann);
            let clock = rig.engine.world.world_ic_now().at;
            if told {
                held = clock;
                asked += 1;
            }
            let most = SKIP_PERIOD_SECS * crate::clock::SKIP_IC_SECS_PER_STEP;
            assert!(clock - held < most, "second {second}: {held} of {clock}");
        }
        assert_eq!(rig.engine.world.world_timeline().skip(), None);
        assert_eq!(
            asked, 5,
            "as it began, three times on the way, and at the end"
        );
    }

    /// **What may not go on in a skip ends it before the step** of the second.
    #[test]
    fn a_module_ends_a_skip_before_its_step() {
        #[derive(Clone, Default)]
        struct Busy(bool);
        let mut registry = Registry::new();
        register(&mut registry).unwrap();
        let mut toy = Registrar::new(&mut registry, "toy");
        let hulls = toy.panel_section("port.fleet/hulls").unwrap();
        let work = toy.panel_section("port.jobs/work").unwrap();
        toy.state(Busy::default());
        toy.before_skip_step(|ctx| {
            if ctx.w.module_state::<Busy>().is_some_and(|busy| busy.0) {
                ctx.stop_world_time_skip().unwrap();
            }
        });
        let mut rig = Rig::over(registry, hulls, work);
        let mut timeline = rig.engine.world.world_timeline().clone();
        timeline.start_skip(START, 86_400).unwrap();
        rig.engine.world.set_world_timeline(timeline);
        rig.second();
        let clock = rig.engine.world.world_ic_now().at;
        assert_eq!(clock, START + 3_600, "nothing is in the way");
        rig.engine.world.module_state_mut::<Busy>().unwrap().0 = true;
        rig.second();
        assert_eq!(rig.engine.world.world_ic_now().at, clock + 1);
        assert_eq!(rig.engine.world.world_timeline().skip(), None);
    }

    /// The world loop sends while the clock is frozen, and the tick can follow it in the same
    /// second when the clock runs again.
    #[test]
    fn a_second_call_in_one_second_waits_for_the_next() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.mark(&hulls, ann);
        assert_eq!(rig.second().len(), 1);
        assert_eq!(next_due_unix_ms(&rig.engine.world), None);
        rig.mark(&hulls, ann);
        let mut out = Outbox::new();
        send_due(&mut rig.engine.world, &rig.engine.registry, &mut out);
        assert_eq!(frames(&out), []);
        let next = (rig.now + 1) * 1_000;
        assert_eq!(next_due_unix_ms(&rig.engine.world), Some(next));
        let hint = json!({ "port.fleet/hulls": 2 });
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
    }

    #[test]
    fn a_mark_is_told_to_its_reader_and_to_nobody_else() {
        let mut rig = Rig::online();
        let (hulls, ann, ben) = (rig.hulls.clone(), rig.ann, rig.ben);
        rig.mark(&hulls, ann);
        let readers: Vec<ObjId> = rig.second().into_iter().map(|(reader, _)| reader).collect();
        assert_eq!(readers, [ann]);
        assert_eq!(hulls.revision(&rig.engine.world, ann), 1);
        assert_eq!(hulls.revision(&rig.engine.world, ben), 0);
    }

    #[test]
    fn a_client_that_asks_on_the_hint_reads_the_new_record_and_the_same_number() {
        let mut rig = Rig::online();
        let ann = rig.ann;
        rig.step(Inbound::Cmd {
            conn: 1,
            actor: ann,
            line: "+put".into(),
        });
        // Asked before the hint: the answer has the number that the hint will bring, so the
        // client does not ask twice.
        let fresh = json!({ "record": 1, "revision": 1 });
        assert_eq!(rig.ask(1, ann), fresh);
        let hint = json!({ "port.fleet/hulls": 1 });
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
        assert_eq!(rig.ask(1, ann), fresh);
    }

    #[test]
    fn a_mark_for_somebody_who_is_not_on_leaves_nothing_behind() {
        let mut rig = Rig::new();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        for _ in 0..3 {
            rig.mark(&hulls, ann);
        }
        assert_eq!(rig.counted(), 0);
        assert!(rig.engine.world.panel_changes.due.is_empty());
        assert_eq!(rig.second(), []);
    }

    /// Two connections of one player are one reader: one frame, which the session layer gives to
    /// both, and the counts end with the last of them.
    #[test]
    fn a_player_with_two_connections_has_one_count() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.mark(&hulls, ann);
        rig.connect(3, ann);
        let hint = json!({ "port.fleet/hulls": 1 });
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
        rig.disconnect(1, ann, DisconnectKind::Quit);
        rig.mark(&hulls, ann);
        let hint = json!({ "port.fleet/hulls": 2 });
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
    }

    /// The counts of a player who left are gone, and the marks of their absence with them. Their
    /// client may still hold a number, so a count that begins again must not look like the old one.
    #[test]
    fn a_player_who_comes_back_is_told_that_the_count_began_again() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.mark(&hulls, ann);
        rig.second();
        rig.disconnect(1, ann, DisconnectKind::Quit);
        assert_eq!(rig.second(), []);
        assert_eq!(rig.counted(), 1, "only the player who is on is counted");
        rig.mark(&hulls, ann);

        rig.connect(4, ann);
        let back = rig.now;
        rig.mark(&hulls, ann);
        assert_eq!(
            rig.second(),
            [(ann, frame(back, &json!({ "port.fleet/hulls": 1 })))],
            "the same number as before, under another start"
        );
        assert_ne!(back, START);
    }

    /// The first frame needs no mark. After a restart the gateway still holds the players, and
    /// what their clients hold may have changed while nobody was counted.
    #[test]
    fn a_player_who_is_taken_back_after_a_restart_hears_that_the_count_began_again() {
        let mut rig = Rig::new();
        let ann = rig.ann;
        rig.engine.reattach(1, ann, true, &mut Outbox::new());
        assert_eq!(rig.second(), [(ann, frame(START, &json!({})))]);
        assert_eq!(rig.second(), []);
    }

    /// A gateway can lose its link while the server runs on. A frame sent then reaches nobody, and
    /// the mark behind it is spent, so the frame comes again when the gateway is back.
    #[test]
    fn a_frame_that_was_lost_while_the_gateway_was_away_comes_again() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        let hint = json!({ "port.fleet/hulls": 1 });
        rig.disconnect(1, ann, DisconnectKind::Lost);
        rig.mark(&hulls, ann);
        assert_eq!(rig.second(), [(ann, frame(START, &hint))], "the lost one");
        assert_eq!(rig.second(), []);
        rig.engine.reattach(1, ann, true, &mut Outbox::new());
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
    }

    /// A client that connects to a player who is on already has seen no frame yet. It has to learn
    /// when the count began, or it cannot tell a count that begins again from the old one.
    #[test]
    fn every_new_connection_is_told_when_the_count_began() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.mark(&hulls, ann);
        rig.second();
        let told = [(ann, frame(START, &json!({ "port.fleet/hulls": 1 })))];
        // A second device.
        rig.connect(3, ann);
        assert_eq!(rig.second(), told);
        // A page that is loaded again, after its old link dropped.
        for conn in [1, 3] {
            rig.disconnect(conn, ann, DisconnectKind::Lost);
        }
        rig.connect(4, ann);
        assert_eq!(rig.second(), told);
        assert_eq!(rig.second(), []);
    }

    #[test]
    fn a_player_who_is_back_within_the_second_is_told_that_the_count_began_again() {
        let mut rig = Rig::new();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.connect(1, ann);
        rig.mark(&hulls, ann);
        rig.disconnect(1, ann, DisconnectKind::Quit);
        // The tick comes in the same second, and a count that began now would look like this one.
        rig.engine
            .fire_due((START + 1) * 1_000, &mut Outbox::new(), &mut Effects::new());
        // Most writers mark only for those who are on, so this change is not counted.
        rig.mark(&hulls, ann);
        assert_eq!(hulls.revision(&rig.engine.world, ann), 1);
        assert_eq!(started_utc(&rig.engine.world, ann), None);
        rig.connect(2, ann);
        rig.mark(&hulls, ann);
        rig.now += 1;
        let hint = json!({ "port.fleet/hulls": 1 });
        assert_eq!(rig.second(), [(ann, frame(START + 1, &hint))]);

        rig.disconnect(2, ann, DisconnectKind::Quit);
        rig.second();
        assert_eq!(rig.counted(), 0, "and gone once the clock has moved on");
    }

    /// A player whose link dropped is still on. The frames go to their session, which keeps the
    /// newest one for the resume.
    #[test]
    fn a_player_whose_link_dropped_is_still_counted() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.disconnect(1, ann, DisconnectKind::Lost);
        rig.mark(&hulls, ann);
        let hint = json!({ "port.fleet/hulls": 1 });
        assert_eq!(rig.second(), [(ann, frame(START, &hint))]);
        rig.step(Inbound::SessionGone { actor: ann });
        rig.second();
        assert_eq!(rig.counted(), 1);
    }

    #[test]
    fn a_destroyed_player_is_forgotten() {
        let mut rig = Rig::online();
        let ann = rig.ann;
        rig.engine.world.destroy(ann).unwrap();
        assert_eq!(rig.second(), []);
        assert_eq!(rig.counted(), 1);
    }

    /// The tick can share its step with another tick's write. When that write fails, the frame
    /// still goes out, because the mark behind it is spent.
    #[test]
    fn a_hint_is_not_lost_with_the_write_of_another_tick() {
        let mut rig = Rig::online();
        let (hulls, ann) = (rig.hulls.clone(), rig.ann);
        rig.mark(&hulls, ann);
        rig.now += 1;
        let out = rig.fire();
        assert_eq!(frames(&out).len(), 1);
        assert!(
            out.classes()
                .iter()
                .all(|class| class.releases_on(DeliveryOutcome::Aborted))
        );
    }

    #[test]
    fn a_server_that_counts_no_section_sends_nothing() {
        let mut registry = Registry::new();
        register(&mut registry).unwrap();
        let loose = PanelSectionHandle::new("port.fleet/hulls".into());
        let mut rig = Rig::over(registry, loose.clone(), loose);
        let ann = rig.ann;
        rig.connect(1, ann);
        assert_eq!(rig.second(), []);
        rig.disconnect(1, ann, DisconnectKind::Quit);
        rig.second();
        assert_eq!(rig.counted(), 0);
    }

    #[test]
    fn a_section_has_one_owner() {
        let mut registry = Registry::new();
        let mut toy = Registrar::new(&mut registry, "toy");
        toy.panel_section("port.fleet/hulls").unwrap();
        let mut other = Registrar::new(&mut registry, "other");
        let taken = other.panel_section("Port.Fleet/Hulls").unwrap_err();
        assert!(matches!(
            taken,
            ModError::Conflict { what: "panel section", ref owner, .. } if owner == "toy"
        ));
    }
}
