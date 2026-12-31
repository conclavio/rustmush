//! **A restart in a skip of the clock, and right after one**: the clock never goes back behind a write
//! that the store holds.

#![cfg(test)]

use super::*;

/// **A skip and a restart in its middle**: a step moves the clock inside a second whose checkpoint is
/// written already, so the batch that follows the step carries another. The store never holds a write
/// from after its checkpoint, the clock goes on from there, and the skip is over.
#[tokio::test]
async fn a_restart_in_the_middle_of_a_skip_goes_on_from_the_last_write() {
    use crate::timeline::{OutagePolicy, apply_boot_outage_policy, hydrate_world_timeline};
    use mush_store::{InMemoryStore, WriteBatch};

    let store = InMemoryStore::new();
    let clock = mush_core::GameClock {
        ic_ratio: 24,
        epoch_offset: 0,
    };
    let mut world = World::new_minimal();
    hydrate_world_timeline(&mut world, &store, clock)
        .await
        .unwrap();
    apply_boot_outage_policy(&mut world, &store, 1_000, OutagePolicy::default())
        .await
        .unwrap();
    let mut engine = Engine::new(world, base_registry());
    engine.set_now(1_000);
    let mut timeline = engine.world.world_timeline().clone();
    timeline.start_skip(1_000, 86_400).unwrap();
    engine.world.set_world_timeline(timeline);

    engine.set_now(1_001);
    let write = |engine: &mut Engine| world_clock_checkpoint_rider(engine);
    let first = write(&mut engine).expect("the second's checkpoint");
    assert!(write(&mut engine).is_none(), "one is enough");
    let (mut out, mut fx) = (Outbox::new(), Effects::new());
    engine.fire_due(1_001_000, &mut out, &mut fx);
    let stamp = engine.world.world_ic_now().at;
    assert_eq!(stamp, 24_000 + 3_600);
    let second = write(&mut engine).expect("another after the step");
    assert!(write(&mut engine).is_none(), "one a step");
    for (serial, op) in [(1, first), (2, second)] {
        let batch = WriteBatch {
            serial,
            module_ops: vec![op],
            durable: true,
            ..WriteBatch::default()
        };
        store.write(batch).await.unwrap();
    }

    // The same second, a short stop and a long one.
    for (boot, frozen) in [(1_001, false), (1_015, false), (1_100, true)] {
        let mut booted = World::new_minimal();
        hydrate_world_timeline(&mut booted, &store, clock)
            .await
            .unwrap();
        let store = InMemoryStore::new();
        apply_boot_outage_policy(&mut booted, &store, boot, OutagePolicy::default())
            .await
            .unwrap();
        assert_eq!(booted.world_ic_now().at, stamp, "boot at {boot}");
        assert_eq!(booted.world_timeline().skip(), None);
        let mut engine = Engine::new(booted, base_registry());
        engine.set_now(boot + 1);
        engine.fire_due((boot + 1) * 1_000, &mut out, &mut fx);
        let next = stamp + if frozen { 0 } else { 24 };
        assert_eq!(engine.world.world_ic_now().at, next, "boot at {boot}");
        assert_eq!(engine.world.game_clock().ic_unix(boot + 1), next);
    }
}

/// **A restart right after a skip began, stopped or ended by itself does not set the clock back.** Each
/// of the three writes the timeline's state, which lands after the checkpoint of its batch; a stamp in
/// that batch is never later than the clock of the world that boots from it.
#[tokio::test]
async fn a_restart_right_after_a_skip_goes_on_from_the_last_write() {
    use crate::timeline::{OutagePolicy, apply_boot_outage_policy, hydrate_world_timeline};
    use mush_store::InMemoryStore;

    let clock = mush_core::GameClock {
        ic_ratio: 24,
        epoch_offset: 0,
    };
    for (case, act_at, stamp) in [
        ("begun", 1_007, 24_000 + 7 * 24),
        ("stopped", 1_009, 24_000 + 7 * 24 + 2 * 3_600),
        ("ended", 1_009, 24_000 + 7 * 24 + 2 * 3_600),
    ] {
        for boot_after in [0, 1] {
            let store = InMemoryStore::new();
            let mut world = World::new_minimal();
            hydrate_world_timeline(&mut world, &store, clock)
                .await
                .unwrap();
            apply_boot_outage_policy(&mut world, &store, 1_000, OutagePolicy::default())
                .await
                .unwrap();
            let mut registry = base_registry();
            let mut toy = Registrar::new(&mut registry, "toy");
            let span = if case == "ended" { 7_200 } else { 86_400 };
            let act = move |start: bool| {
                move |ctx: &mut Ctx<'_>| {
                    let done = if start {
                        ctx.start_world_time_skip(span).map(drop)
                    } else {
                        ctx.stop_world_time_skip().map(drop)
                    };
                    done.map_err(|error| CmdError::msg(error.to_string()))
                }
            };
            for (name, start) in [("+skip", true), ("+stop", false)] {
                let spec = CommandSpec {
                    name: name.into(),
                    ..CommandSpec::default()
                };
                toy.command(spec, Arc::new(act(start))).unwrap();
            }
            let mut engine = Engine::new(world, registry);
            let (mut out, mut fx, mut serial) = (Outbox::new(), Effects::new(), 0);
            let type_line =
                |engine: &mut Engine, out: &mut Outbox, fx: &mut Effects, line: &str| {
                    let line = Inbound::Cmd {
                        conn: 1,
                        actor: GOD,
                        line: line.into(),
                    };
                    engine.step(line, out, fx);
                };
            engine.set_now(1_000);
            let _ = flush_to_store(&mut engine, &store, &mut serial).await;

            engine.set_now(1_007);
            type_line(&mut engine, &mut out, &mut fx, "+skip");
            assert!(engine.world.world_timeline().skip().is_some(), "{case}");
            if case != "begun" {
                // Nothing is written in the steps between.
                let _ = flush_to_store(&mut engine, &store, &mut serial).await;
                for now in 1_008..=act_at {
                    engine.set_now(now);
                    engine.fire_due(now * 1_000, &mut out, &mut fx);
                }
                if case == "stopped" {
                    type_line(&mut engine, &mut out, &mut fx, "+stop");
                }
                assert_eq!(engine.world.world_timeline().skip(), None, "{case}");
            }
            engine
                .world
                .create(ObjKind::Thing, "a receipt", GOD, Some(LIMBO))
                .expect("creates");
            assert_eq!(engine.world.world_ic_now().at, stamp, "{case}");
            flush_to_store(&mut engine, &store, &mut serial)
                .await
                .expect("a batch");

            let boot = act_at + boot_after;
            let mut booted = World::new_minimal();
            hydrate_world_timeline(&mut booted, &store, clock)
                .await
                .unwrap();
            apply_boot_outage_policy(&mut booted, &store, boot, OutagePolicy::default())
                .await
                .unwrap();
            assert_eq!(booted.world_ic_now().at, stamp, "{case}, boot at {boot}");
        }
    }
}
