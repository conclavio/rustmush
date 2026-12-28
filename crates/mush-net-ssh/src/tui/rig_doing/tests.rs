//! What a rig does, in words and in real time, and which orders the server refuses meanwhile. The twin of the web is
//! `rigDoing.test.ts`.

#![cfg(test)]

use serde_json::{Value, json};

use super::*;

fn of(doing: Value, run: &Value) -> RigDoing {
    RigDoing::read(&json!({ "doing": doing, "run": run })).expect("it does something")
}

fn act(kind: &str, due_ic: i64) -> RigDoing {
    let doing = json!({ "kind": kind, "started_ic": 0, "due_ic": due_ic });
    of(doing, &Value::Null)
}

#[test]
fn the_words_are_those_of_the_other_clients() {
    let kinds = [
        ("launch", "Going down the ramp"),
        ("drive", "Driving"),
        ("scan", "Scanning"),
        ("sound", "Sounding"),
        ("mine", "Mining"),
        ("recover", "Coming back to the bay"),
        ("unload", "Unloading into the hold"),
        ("dump", "Emptying the hopper"),
        ("tow", "tow"),
    ];
    for (kind, words) in kinds {
        assert_eq!(act(kind, 9).words(), words);
    }
    let mine = |k: i64, cycles: i64| json!({ "kind": "mine", "started_ic": 0, "due_ic": 9, "k": k, "cycles": cycles, "ore": "carbon ore" });
    let words = |doing, run| of(doing, &run).words();
    assert_eq!(
        words(mine(2, 4), json!({ "blind": false })),
        "Mining carbon ore, cycle 2 of 4"
    );
    assert_eq!(words(mine(1, 1), Value::Null), "Mining carbon ore");
    assert_eq!(words(mine(1, 1), json!({ "blind": true })), "Coring");
}

#[test]
fn the_time_is_real_time_and_ends_as_finishing() {
    let left = |due: i64, now| act("scan", due).time_left(now, 24);
    assert_eq!(left(24 * 70, Some(0)), "1:10 left");
    assert_eq!(left(24 * 5, Some(1)), "0:05 left");
    assert_eq!(left(24 * 3_599, Some(0)), "59:59 left");
    assert_eq!(left(24 * 3_900, Some(0)), "1 h 05 m left");
    assert_eq!(left(24 * 70, None), "");
    assert_eq!(left(24, Some(24)), "finishing");
    assert_eq!(left(24, Some(9_000)), "finishing");
    // By the rate that the server says.
    assert_eq!(act("scan", 24 * 70).time_left(Some(0), 48), "0:35 left");
    assert_eq!(act("mine", 24 * 70).busy_words(Some(0), 24), "Mining, 1:10");
    assert_eq!(act("mine", 24 * 70).busy_words(None, 24), "Mining");
    let done = |now| act("scan", 600).done_of(now, 40);
    assert_eq!(
        [None, Some(-9), Some(300), Some(600), Some(9_000)].map(done),
        [0, 0, 20, 40, 40]
    );
    // It does not invent a time.
    for rig in [
        json!({ "doing": null }),
        json!({ "act": { "kind": "scan", "due_ic": 9 } }),
        json!({ "doing": { "kind": "scan", "due_ic": 9 } }),
    ] {
        assert_eq!(RigDoing::read(&rig), None);
    }
}

#[test]
fn an_order_is_off_where_the_server_refuses_it() {
    let orders = [
        "launch go",
        "recover go",
        "dump",
        "unload",
        "mine go",
        "mine carbon 2",
        "scan go",
        "sound quiet go",
        "drive C117 go",
        "drive C117",
        "tow #4 go",
        "tow #4",
        "mine stop",
        "plan C117 go",
        "posture hold",
    ];
    let refused = |kind: &str| {
        let doing = act(kind, 9);
        let off = |order: &&str| doing.refuses(&format!("+tv/1 {order}"));
        orders.into_iter().filter(off).collect::<Vec<_>>()
    };
    assert_eq!(refused("scan"), orders[..11]);
    // A rig that drills also scans, sounds, looks at a way, and stops.
    let run = [&orders[..6], &["drive C117 go", "tow #4 go"]].concat();
    assert_eq!(refused("mine"), run);
    assert!(act("scan", 9).refuses("+tv/1/launch mind=filed:4"));
    let lines = [
        "+tv/2 scan go",
        "+tv/1/launch",
        "+tv/bay out",
        "+tv",
        "+ship/plan ceres",
    ];
    assert_eq!(lines.map(rig_ordered), [Some(2), Some(1), None, None, None]);
}

#[test]
fn the_clock_runs_on_and_a_late_reading_does_not_set_it_back() {
    let mut clock = GameClock::default();
    assert_eq!(clock.at(100), None);
    clock.read(5_000, 100);
    assert_eq!(clock.at(110), Some(5_240));
    // It came two seconds late.
    clock.read(5_192, 110);
    assert_eq!(clock.at(110), Some(5_240));
    clock.read_frame(&json!({ "now_ic": 5_300 }), 110);
    assert_eq!(clock.at(110), Some(5_300));
    // A rig that began long ago says only that it is not earlier now.
    let rig = |ic: i64| json!({ "rig": { "doing": { "started_ic": ic } } });
    clock.read_frame(&rig(10), 110);
    assert_eq!(clock.at(110), Some(5_300));
    clock.read_frame(&rig(5_400), 110);
    assert_eq!(clock.at(110), Some(5_400));
    // Somebody set the clock back.
    clock.read(50, 110);
    assert_eq!(clock.at(110), Some(50));
}

#[test]
fn the_rate_is_what_the_server_says_and_24_until_then() {
    assert_eq!(ic_rate(&json!({ "now_ic": 5_000 })), 24);
    assert_eq!(ic_rate(&json!({ "ic_rate": 100 })), 100);
    for none in [json!(0), json!(-24), json!("100"), Value::Null] {
        assert_eq!(ic_rate(&json!({ "ic_rate": none })), 24);
    }

    let mut clock = GameClock::default();
    assert_eq!(clock.rate(), 24);
    clock.read_frame(&json!({ "now_ic": 5_000, "ic_rate": 24 }), 100);
    clock.read_frame(&json!({ "now_ic": 5_240, "ic_rate": 100 }), 110);
    assert_eq!((clock.at(110), clock.rate()), (Some(5_240), 100));
    assert_eq!(clock.at(111), Some(5_340));
    // A frame that says nothing of the rate changes none.
    clock.read_frame(&json!({ "now_ic": 5_340 }), 111);
    assert_eq!(clock.rate(), 100);
    // Staff lowered the rate one second after that frame. The clock ran on at 100 for 39 seconds more, and goes back.
    clock.read_frame(&json!({ "now_ic": 6_376, "ic_rate": 24 }), 151);
    assert_eq!(clock.at(151), Some(6_376));
    assert_eq!(clock.at(152), Some(6_400));
    // At the same rate one that came late does not set it back.
    clock.read_frame(&json!({ "now_ic": 6_352, "ic_rate": 24 }), 152);
    assert_eq!(clock.at(152), Some(6_400));
}

/// Staff let the clock run ahead at the same rate: each frame is taken over, and none sets it back.
#[test]
fn a_clock_that_runs_ahead_is_followed_and_never_goes_back() {
    let mut clock = GameClock::default();
    let mut last = 0;
    for second in 0..20 {
        let told = 5_000 + second * 3_600;
        clock.read_frame(&json!({ "now_ic": told, "ic_rate": 24 }), 100 + second);
        assert_eq!(clock.at(100 + second), Some(told));
        assert!(told > last);
        last = told;
    }
    // The skip is over.
    assert_eq!(clock.at(129), Some(last + 10 * 24));
}
