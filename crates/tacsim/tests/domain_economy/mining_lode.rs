//! **The lode test at Ahuna Flank**: the stories of a hand that takes a pocket one core at a time.
//! The switch is \[tacsim.surface\].trial_site; every other story of `mining.rs` runs with it off.
//! What lies in a pocket is read here from the same pure functions and the same key as the server.

use super::*;

use tacsim::port::tv::MINE_HOLE_CHANGED;
use tacsim::surface::geology::BodyGeology;
use tacsim::surface::lode::{Core, Echo, Hole, Lode, LodeTrial, Strength};

/// The 22 goods that a core is sorted into, and the four ores.
fn hopper_kinds(tw: &TestWorld) -> Vec<String> {
    store(tw)
        .goods()
        .expect("the goods table")
        .goods
        .iter()
        .filter(|good| good.stowage.as_str() == "stow.ore")
        .map(|good| good.id.to_string())
        .collect()
}

fn trial() -> Rig {
    stocked_with(Roster {
        lode: true,
        ..Roster::default()
    })
}

/// The ground as the test may read it.
struct Truth {
    lode: Lode,
    body: Arc<BodyGeology>,
    origin: (i64, i64),
}

impl Truth {
    fn of(tw: &TestWorld) -> Truth {
        let (spec, _) = spec_of(tw, AHUNA);
        let trial = LodeTrial {
            site: AHUNA.to_owned(),
            table: None,
        };
        Truth {
            lode: Lode::load(&trial, store(tw).goods().expect("the goods table"), 3)
                .expect("the shipped table"),
            body: tacsim::surface::body_geology(tw.world(), &cid("ceres")).expect("Ceres"),
            origin: spec.origin,
        }
    }

    fn ask<T>(&self, at: &Pick, family: OreFamily, read: impl Fn(&Lode, &Hole<'_>) -> T) -> T {
        let x = self.origin.0 + at.pocket.0;
        let mac = secret(KEY_1).mac();
        read(
            &self.lode,
            &Hole {
                mac: &mac,
                body: &self.body,
                pocket: (
                    self.body.lattice().norm_pocket(x).expect("on the lattice"),
                    self.origin.1 + at.pocket.1,
                ),
                family,
                tonnes: at.tonnes[usize::from(family.code())],
            },
        )
    }

    fn cores(&self, at: &Pick) -> Vec<Core> {
        self.ask(at, OreFamily::Metals, Lode::cores)
    }

    fn echo(&self, at: &Pick) -> Option<Echo> {
        self.ask(at, OreFamily::Metals, Lode::echo)
    }
}

/// A pocket of metal alone, on soft ground.
fn metal(p: &Pick) -> bool {
    p.footing != Footing::Rock && p.families() == 1 && p.tonnes[0] > 0
}

/// The one rig's row of the frame that `who` gets, and the frame's `site` block.
fn rig_frame(rig: &mut Rig, who: ObjId) -> (Value, Value) {
    let frame = map_frame(rig, who, json!({ "view": "site", "family": "metals" }));
    (frame["site"]["rigs"][0].clone(), frame["site"].clone())
}

fn census(rig: &mut Rig) -> i128 {
    let out = run(&mut rig.tw, GOD, "@industry/census");
    out.split("balance=")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next()?.parse().ok())
        .expect("a balance")
}

/// `text` with the address, and with what the way home costs.
fn same(text: &str, at: &Pick) -> String {
    let text = text.replace(&at.addr, "<addr>");
    match (text.find("charge "), text.find(" % after the trip home")) {
        (Some(from), Some(to)) if from < to => format!("{}{}", &text[..from], &text[to..]),
        _ => text,
    }
}

/// **A pocket from the echo to the last tonne.** The sounding tells an echo and no class. Each core
/// puts what the ground holds into the hopper, at the same weight, and asks whether to go deeper.
/// The order that the question carries starts one core only: the same order again is refused while
/// it runs and after it. Nothing is lost or made: the census and the pocket's cursor agree.
#[test]
#[allow(clippy::too_many_lines)]
fn a_pocket_is_taken_core_by_core() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let at = pick(&all, "CORES", |p| {
        metal(p) && (7..=9).contains(&p.tonnes[0]) && {
            let cores = truth.cores(p);
            cores.iter().any(|core| core.crushed) && cores.iter().any(|core| !core.crushed)
        }
    });
    let cores = truth.cores(&at);
    let echo = truth.echo(&at).expect("an echo").text();
    launched(&mut rig, pilot, 1, tv);
    let before = census(&mut rig);
    let vault = block_vault(&rig.tw, AHUNA, at.letter());
    let ground = pool(&mut rig.tw, vault, "metal_ore");

    let heard = sounded_at(&mut rig, pilot, 1, tv, &at);
    assert!(heard.contains(&format!("{} {echo}", at.addr)), "{heard}");
    for word in ["lean", "fair", "rich"] {
        assert!(!heard.contains(word), "a class is told: {heard}");
    }
    let (row, site) = rig_frame(&mut rig, pilot);
    assert_eq!(site["echoes"], json!(true));
    assert_eq!(
        (
            &row["contents"],
            &row["hopper_worth_cr"],
            &row["ask"],
            &row["find"]
        ),
        (&json!([]), &json!(0), &Value::Null, &Value::Null)
    );
    let reading = site["readings"]
        .as_array()
        .and_then(|rows| rows.iter().find(|row| row["target"] == at.addr.as_str()))
        .cloned()
        .expect("the pocket's reading");
    assert_eq!(
        reading["text"],
        json!(format!("{} metals: {echo}", at.addr))
    );
    assert_eq!(
        (&reading["family"], &reading["grade"]),
        (&json!("metals"), &Value::Null)
    );
    assert_eq!(reading["hint"]["drilled_t"], json!(0));

    let (preview, queued) = command(&mut rig, pilot, "+tv/1 mine 3");
    assert!(queued.is_empty());
    assert!(
        preview.contains("At Ahuna Flank a rig takes one core at a time.")
            && preview.contains(&format!(
                "would core {} for metal ore, {echo}: 1 core, 720 IC s",
                at.addr
            ))
            && preview.contains("The drill is cool."),
        "{preview}"
    );

    let goods = store(&rig.tw).goods().expect("the goods table").clone();
    let hop = hopper(&rig.tw, tv);
    let mut order = "+tv/1 mine go".to_owned();
    let mut held = 0;
    for (n, core) in cores.iter().enumerate() {
        let _ = act_go(&mut rig, pilot, &order);
        let run = run_of(&mut rig.tw, tv).expect("a core in flight");
        assert_eq!(
            (run.core_from_t, run.secs, run.blind),
            (Some(core.from_t), 720, true)
        );
        if n > 0 {
            let (out, queued) = command(&mut rig, pilot, &order);
            assert!(
                queued.is_empty() && out.contains("Rig 1 is drilling"),
                "{out}"
            );
        }
        let (heard, _) = cycle(&mut rig, tv, pilot);
        let last = record_of(&mut rig.tw, tv)
            .and_then(|record| record.last)
            .expect("an outcome");
        let kg: u64 = last
            .moved
            .iter()
            .map(|(good, qty)| {
                qty * goods
                    .good(good)
                    .and_then(|g| g.mass_kg_per_unit())
                    .expect("weighs")
            })
            .sum();
        assert_eq!(kg, u64::from(core.tonnes) * 1_000, "{:?}", last.moved);
        assert_eq!(
            last.mined.as_ref().map(|mined| mined.tonnes),
            Some(core.tonnes)
        );
        assert!(
            heard.contains(&format!("Rig 1 cored {}: ", at.addr)),
            "{heard}"
        );
        assert_eq!(heard.contains("crushed. It was "), core.crushed, "{heard}");
        held += core.tonnes;
        if n > 0 {
            let (out, queued) = command(&mut rig, pilot, &order);
            assert!(queued.is_empty(), "{out}");
            assert_eq!(out.trim(), MINE_HOLE_CHANGED);
        }
        let (row, site) = rig_frame(&mut rig, pilot);
        let drilled = site["readings"].to_string();
        assert!(
            drilled.contains(&format!("{echo}, drilled to {held} t")),
            "{drilled}"
        );
        let worth: Vec<u64> = row["contents"]
            .as_array()
            .expect("contents")
            .iter()
            .map(|item| item["worth_cr"].as_u64().expect("a worth"))
            .collect();
        assert!(worth.is_sorted_by(|a, b| a >= b), "{row}");
        assert_eq!(row["hopper_worth_cr"], json!(worth.iter().sum::<u64>()));
        match core.sign {
            None => {
                assert_eq!(row["ask"], Value::Null, "nothing is left to ask about");
                assert!(heard.contains("is worked out for metal ore."), "{heard}");
            }
            Some(sign) => {
                let (heat, pct) = truth.lode.heat(held);
                let ask = &row["ask"];
                order = format!("+tv/1 mine metals at={}:{held} go", at.addr);
                assert_eq!(
                    ask,
                    &json!({
                        "addr": at.addr,
                        "sign": sign.word(),
                        "odd_below": core.odd_below,
                        "heat": heat,
                        "crush_pct": pct,
                        "text": truth.lode.question(sign, core.odd_below, held),
                        "yes": order,
                    })
                );
                let question = format!(
                    "{} Go deeper? {order}",
                    ask["text"].as_str().expect("a text")
                );
                assert!(heard.contains(&question), "{heard}");
            }
        }
    }
    assert_eq!(held, u32::from(at.tonnes[0]));
    let drawn = cursor_of(&mut rig.tw, at.deposit(AHUNA, OreFamily::Metals))
        .and_then(|cursor| cursor.row(at.number()).map(|row| row.drawn_t));
    assert_eq!(drawn, Some(held));
    assert_eq!(
        pool(&mut rig.tw, vault, "metal_ore"),
        ground - u64::from(held)
    );
    let plain = pool(&mut rig.tw, hop, "metal_ore");
    assert!(plain >= u64::from(u32::try_from(cores.len()).expect("fits")));
    assert_eq!(census(&mut rig), before, "no matter is lost or made");
    sweep(&mut rig.tw, 61);
    let quarantined = rig
        .tw
        .world()
        .module_state::<mush_industry::IndustryStore>()
        .expect("the industry store")
        .quarantined();
    assert!(quarantined.is_empty(), "{quarantined:?}");
    let (out, _) = command(&mut rig, pilot, "+tv/1 mine");
    assert_eq!(
        out.trim(),
        format!("{} is worked out for metal ore.", at.addr)
    );
    no_refused_writes(&rig.tw);
}

/// **Two pockets with one echo read the same**, however different they are: a deep one that is rich
/// and a deep one that is fair. The sounding, the map, `+tv`, the arrival, the core's preview and
/// the plan's preview hold the same words.
#[test]
fn a_rich_and_a_fair_pocket_with_one_echo_read_the_same() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let deep = |word: Word| {
        let truth = &truth;
        all.iter()
            .filter(move |p| metal(p) && p.classes[0] == word && p.tonnes[0] >= 12)
            .map(move |p| (p.clone(), truth.echo(p)))
            .collect::<Vec<_>>()
    };
    let (rich, fair) = deep(Word::Rich)
        .into_iter()
        .find_map(|(rich, echo)| {
            let twin = deep(Word::Fair)
                .into_iter()
                .find(|(_, other)| *other == echo)?;
            (rich.tonnes[0] > 14).then_some((rich, twin.0))
        })
        .expect("a rich and a fair pocket with one echo");
    launched(&mut rig, pilot, 1, tv);
    let mut told: Vec<Vec<String>> = Vec::new();
    for at in [&rich, &fair] {
        let sounded = sounded_at(&mut rig, pilot, 1, tv, at);
        let own = format!("{} {}", at.addr, truth.echo(at).expect("an echo").text());
        assert!(sounded.contains(&own), "{sounded}");
        for word in ["lean", "fair", "rich"] {
            assert!(!sounded.contains(word), "{sounded}");
        }
        let (_, site) = rig_frame(&mut rig, pilot);
        let reading = site["readings"]
            .as_array()
            .and_then(|rows| rows.iter().find(|row| row["target"] == at.addr.as_str()))
            .cloned()
            .expect("the reading");
        let mut lines = vec![
            same(&reading["text"].to_string(), at),
            reading["hint"].to_string(),
        ];
        for line in ["+tv/1 mine", "+tv/1 mine metals", "+tv/1 mine ice"] {
            lines.push(same(&command(&mut rig, pilot, line).0, at));
        }
        let plan = command(&mut rig, pilot, &format!("+tv/1 plan {}", at.addr)).0;
        assert!(
            plan.contains("A plan digs plain ore. It crushes what it passes."),
            "{plan}"
        );
        // Hours of work would tell how much lies there. The plan's own bound is the one figure.
        assert_eq!(plan.matches(" IC h").count(), 1, "{plan}");
        lines.push(same(&plan, at));
        let status = run(&mut rig.tw, pilot, "+tv");
        let here = status
            .lines()
            .find(|line| line.contains(&own))
            .or_else(|| status.lines().find(|line| line.contains(&at.addr)))
            .expect("the pocket on +tv");
        assert!(here.contains("echo"), "{here}");
        lines.push(
            same(here, at)
                .split("metals: ")
                .nth(1)
                .unwrap_or_default()
                .to_owned(),
        );
        told.push(lines);
    }
    assert_eq!(told[0], told[1]);
}

/// **A pocket that the pilot has not read says nothing**, as at every other site: a barren one, a
/// lean one, a rich one, one with an odd echo and one that is worked out give the same preview and
/// the same answer to `go`. A question's order tells nothing about it either. The core of a barren
/// pocket lifts nothing.
#[test]
fn an_unread_pocket_tells_nothing() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let empty = barren(&all, &[]);
    let lean = pick(&all, "LEAN", |p| metal(p) && p.classes[0] == Word::Lean);
    let rich = pick(&all, "RICH", |p| metal(p) && p.classes[0] == Word::Rich);
    let odd = pick(&all, "ODD", |p| {
        metal(p)
            && truth
                .echo(p)
                .is_some_and(|echo| echo.strength == Strength::Odd)
    });
    let dry = pick(&all, "DRY", |p| {
        metal(p) && ![lean.pocket, rich.pocket, odd.pocket].contains(&p.pocket)
    });
    // Another pilot emptied that one: every map shows its pit.
    let deposit = dry.deposit(AHUNA, OreFamily::Metals);
    let cursor = tacsim::surface::mine::cursor_after(
        cursor_of(&mut rig.tw, deposit).as_ref(),
        deposit,
        dry.number(),
        u32::from(dry.tonnes[0]),
        &tacsim::surface::cursor::PocketLock { tv, ordinal: 99 },
        false,
    )
    .flatten()
    .expect("a drawn cursor");
    put_cursor(&mut rig, cursor);
    launched(&mut rig, pilot, 1, tv);
    let mut told: Vec<Vec<String>> = Vec::new();
    for at in [&empty, &lean, &rich, &odd, &dry] {
        to_cell(&mut rig, tv, at.stand);
        let _ = put_charge(&mut rig, tv, 80_000);
        let mut lines = Vec::new();
        for line in ["+tv/1 mine", "+tv/1 mine 3", "+tv/1 mine metals at=A1:0 go"] {
            let (out, queued) = command(&mut rig, pilot, line);
            assert!(queued.is_empty(), "{out}");
            lines.push(same(&out, at).replace(PIT_WORKED_OUT, ""));
        }
        let named = format!("+tv/1 mine metals at={}:0 go", at.addr);
        let (out, queued) = command(&mut rig, pilot, &named);
        assert!(queued.is_empty());
        assert_eq!(out.trim(), MINE_HOLE_CHANGED);
        // All but the hour, which is another one for each.
        let filed = same(&act_go(&mut rig, pilot, "+tv/1 mine go"), at);
        lines.push(filed.split(": done ").next().unwrap_or_default().to_owned());
        assert_eq!(run_of(&mut rig.tw, tv).map(|run| run.secs), Some(720));
        let (heard, _) = cycle(&mut rig, tv, pilot);
        if at.pocket == empty.pocket || at.pocket == dry.pocket {
            assert!(heard.contains(NOTHING_LIFTED), "{heard}");
            let last = record_of(&mut rig.tw, tv).and_then(|record| record.last);
            assert!(last.is_some_and(|last| last.moved.is_empty()));
        } else {
            assert!(
                heard.contains(&format!("Rig 1 cored {}: ", at.addr)),
                "{heard}"
            );
        }
        told.push(lines);
    }
    for lines in &told {
        assert_eq!(lines, &told[0]);
    }
}

/// Write `cursor` through a typed transaction (staff's hand).
fn put_cursor(rig: &mut Rig, cursor: PocketCursor) {
    let family = handles(&rig.tw).families.pockets;
    let engine = rig.tw.engine_mut();
    let prepared = {
        let mut txn = engine.action_transaction(&family).expect("a transaction");
        let key = cursor.deposit;
        if txn.get(&family, &key).expect("reads").is_some() {
            txn.replace(&family, &key, cursor).expect("replaced");
        } else {
            txn.insert(&family, &key, cursor).expect("inserted");
        }
        txn.prepare().expect("prepares")
    };
    let (ops, install) = prepared.into_parts();
    engine.install_prepared_action(install).expect("installs");
    keep(rig, ops);
}

/// **A question waits as long as a player may be away.** The pilot is offline when the core lands
/// that brings up a find. The rig stays in the hole for six IC days and more: the title, the story,
/// the question and the find are there at the login. After 28 IC days it drives home.
#[test]
fn a_question_and_a_find_wait_for_the_pilot() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let found = |p: &Pick| {
        truth
            .cores(p)
            .iter()
            .position(|core| truth.lode.find_of(core).is_some())
    };
    let at = pick(&all, "FIND", |p| {
        metal(p) && found(p).is_some_and(|n| n <= 2 && truth.cores(p)[n].sign.is_some())
    });
    let n = found(&at).expect("a find");
    let core = truth.cores(&at)[n].clone();
    let (good, title, story, _) = truth.lode.find_of(&core).expect("a find");
    launched(&mut rig, pilot, 1, tv);
    let _ = sounded_at(&mut rig, pilot, 1, tv, &at);
    for _ in 0..n {
        let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
        let _ = cycle(&mut rig, tv, pilot);
    }
    let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
    let due = run_of(&mut rig.tw, tv).expect("a core").due_ic;
    crate::plans::disconnect(&mut rig.tw, pilot);
    let _ = to_ic(&mut rig, due);
    let _ = to_ic(&mut rig, due + 60);
    let mut heard = String::new();
    for days in [1, 3, 6] {
        let _ = to_ic(&mut rig, due + days * 86_400);
        let _ = to_ic(&mut rig, due + days * 86_400 + 60);
        let record = record_of(&mut rig.tw, tv).expect("the record");
        assert!(
            record.act.is_none(),
            "the rig drives home after {days} days"
        );
    }
    let events = rig.tw.connect(pilot);
    heard.push_str(&said(&rig.tw, &events, pilot));
    assert!(heard.contains(title), "{heard}");
    for line in story {
        assert!(heard.contains(line.as_str()), "{heard}");
    }
    let depth = core.from_t + core.tonnes;
    let yes = format!("+tv/1 mine metals at={}:{depth} go", at.addr);
    assert!(heard.contains(&format!("Go deeper? {yes}")), "{heard}");
    warm(&mut rig, AHUNA);
    let (row, _) = rig_frame(&mut rig, pilot);
    let ordinal = record_of(&mut rig.tw, tv)
        .map(|record| record.ordinal)
        .expect("a record");
    assert_eq!(row["ask"]["yes"], json!(yes));
    assert_eq!(
        row["find"],
        json!({
            "id": format!("{}-{ordinal}", tv.0),
            "good": good.as_str(),
            "title": title,
            "lines": story,
        })
    );
    let contents = row["contents"].as_array().expect("contents");
    let mine = contents
        .iter()
        .find(|item| item["good"] == good.as_str())
        .expect("the find in the hopper");
    assert_eq!(
        (&mine["is_find"], &mine["prize"]),
        (&json!(true), &json!(false))
    );
    let _ = to_ic(&mut rig, due + 28 * 86_400 + 60);
    let _ = to_ic(&mut rig, due + 28 * 86_400 + 120);
    let act = record_of(&mut rig.tw, tv).and_then(|record| record.act);
    assert_eq!(
        act.map(|act| act.kind),
        Some(ActKind::Recover),
        "home at last"
    );
}

/// **The switch changes no run in flight.** A run that began before it lifts plain ore, by the
/// class. A core that began before it goes off lifts plain ore, its own tonnes.
#[test]
fn a_run_in_flight_when_the_switch_turns_ends_as_it_began() {
    for lode in [true, false] {
        let mut rig = stocked_with(Roster {
            lode: !lode,
            ..Roster::default()
        });
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let all = picks(&mut rig.tw, AHUNA);
        let at = fair7(&all);
        launched(&mut rig, pilot, 1, tv);
        // A real drive, so that the rig's place is a persisted write.
        let to = format!("+tv/1 drive {},{} go", at.stand.0, at.stand.1);
        let _ = act_go(&mut rig, pilot, &to);
        let _ = finish(&mut rig, tv, pilot);
        let _ = act_go(&mut rig, pilot, "+tv/1 sound quiet go");
        let _ = finish(&mut rig, tv, pilot);
        let _ = act_go(&mut rig, pilot, "+tv/1 mine metals 1 go");
        let run = run_of(&mut rig.tw, tv).expect("a run");
        assert_eq!(run.core_from_t.is_some(), !lode);
        rig.roster.lode = lode;
        let mut rig = reboot(rig, &[pilot]);
        for _ in 0..4 {
            let (_, queued) = fire(&mut rig);
            land_all(&mut rig, &queued);
        }
        warm(&mut rig, AHUNA);
        let _ = cycle(&mut rig, tv, pilot);
        let last = record_of(&mut rig.tw, tv)
            .and_then(|record| record.last)
            .expect("an outcome");
        assert!(last.moved.is_empty(), "{:?}", last.moved);
        let hop = hopper(&rig.tw, tv);
        assert_eq!(pool(&mut rig.tw, hop, "metal_ore"), u64::from(run.class_t));
        if lode {
            // The hole goes on as cores, from the depth that the old run left.
            let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
            let core = run_of(&mut rig.tw, tv).expect("a core");
            assert_eq!(core.core_from_t, Some(u32::from(run.class_t)));
            let (heard, _) = cycle(&mut rig, tv, pilot);
            assert!(
                heard.contains(&format!("Rig 1 cored {}: ", at.addr)),
                "{heard}"
            );
        }
        no_refused_writes(&rig.tw);
    }
}

/// **Every kind at once fits the way home**: a hopper with the four ores and the 22 goods unloads
/// in one act, the words count cases, and the ship lifts with all of it aboard. The records hold it
/// at any site, with the switch off.
#[test]
fn a_hopper_of_every_kind_comes_home() {
    let mut rig = stocked();
    let (pilot, row, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let kinds = hopper_kinds(&rig.tw);
    assert_eq!(kinds.len(), 26);
    let (hop, hold) = (hopper(&rig.tw, tv), hold_vault(&rig.tw, &row));
    for (n, good) in kinds.iter().enumerate() {
        let lot = LotId(9_600 + u64::try_from(n).expect("fits"));
        let qty = if good == "metal_ore" { 1 } else { 2 };
        let qty = if ["ice_ore", "carbon_ore", "strategic_ore"].contains(&good.as_str()) {
            1
        } else {
            qty
        };
        seed_pool(&mut rig, hop, good, qty, lot);
    }
    // In the bay too, and at a site without the switch, a mixed hopper is listed.
    let frame = map_frame(&mut rig, pilot, json!({ "view": "site" }));
    let listed = frame["site"]["rigs"][0].clone();
    assert_eq!(
        listed["contents"].as_array().map(Vec::len),
        Some(26),
        "{listed}"
    );
    assert!(listed.get("ask").is_none() && frame["site"].get("echoes").is_none());
    let (preview, _) = command(&mut rig, pilot, "+tv/1 unload");
    assert!(
        preview.contains("2 cases of penny copper") && preview.contains("1 t of metal ore"),
        "{preview}"
    );
    let _ = act_go(&mut rig, pilot, "+tv/1 unload go");
    let _ = finish(&mut rig, tv, pilot);
    for good in &kinds {
        assert_eq!(pool(&mut rig.tw, hop, good), 0, "{good}");
        assert!(pool(&mut rig.tw, hold, good) > 0, "{good}");
    }
    let hull = ObjId(row.hull);
    let ticket = file_and_launch(&mut rig, pilot, hull, "+ship/undock ceres");
    assert_eq!(ticket.manifest.cargo.len(), 26);
    no_refused_writes(&rig.tw);
}

/// **What two people ask for lies in the ground that they name, and its sale is what they count**: staff
/// apply their pack, a pilot takes one core of each ground, flies home, accepts, sells at Matthias Kalu's
/// counter by the commands that the text prints, and hands both favors in.
#[test]
fn the_minerals_that_two_people_ask_for_are_mined_sold_and_counted() {
    let mut rig = trial();
    let pack = tacsim::quest::packs::AHUNA_MINERALS_PACK;
    let plan = run(&mut rig.tw, GOD, &format!("@atlas/pack plan {pack}"));
    let fingerprint = plan
        .split("@atlas/pack apply ")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("{plan}"));
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@atlas/pack apply {fingerprint}"),
    );
    let (pilot, row, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    launched(&mut rig, pilot, 1, tv);
    let hop = hopper(&rig.tw, tv);
    // How many cases of it one core of that grade has: `cases_by_rank` of the table.
    let asked = [
        (
            "quest.dov_smelling_salt",
            "Dov",
            OreFamily::Volatiles,
            "briny",
            "fair",
            ("smelling_salt_ore", "smelling salt", 5),
        ),
        (
            "quest.ma_bone_phosphate",
            "Yusra",
            OreFamily::CarbonFeedstock,
            "dark",
            "good",
            ("bone_phosphate_ore", "bone phosphate", 3),
        ),
    ];
    for (name, _, family, ground, grade, (good, _, need)) in asked {
        let at = pick(&all, name, |p| {
            p.footing != Footing::Rock
                && p.families() == 1
                && truth
                    .ask(p, family, Lode::cores)
                    .first()
                    .is_some_and(|core| core.tonnes >= 2 && core.grade.word() == grade)
        });
        let heard = sounded_at(&mut rig, pilot, 1, tv, &at);
        assert!(
            heard.contains(&at.addr) && heard.contains(&format!("{ground} echo")),
            "{heard}"
        );
        let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
        let _ = cycle(&mut rig, tv, pilot);
        assert_eq!(pool(&mut rig.tw, hop, good), need, "{name}");
    }
    recovered(&mut rig, pilot, tv);
    let hull = ObjId(row.hull);
    let ticket = file_and_launch(&mut rig, pilot, hull, "+ship/undock ceres");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    let hold = hold_vault(&rig.tw, &row);
    let _ = run(&mut rig.tw, pilot, "+ship/leave");

    for (name, first, _, _, _, (good, label, need)) in asked {
        let key = format!("{pack}/{name}");
        let npc = rig
            .tw
            .world()
            .iter()
            .find(|o| {
                let quests = o.attrs.get("quest:definition");
                let quests = quests.and_then(|quests| quests.as_json());
                quests.is_some_and(|quests| quests.to_string().contains(&key))
            })
            .expect("the giver")
            .id;
        // The mining step of the tour has its own story (`domain_world`).
        let mut attr = rig
            .tw
            .world()
            .attr(npc, "quest:definition")
            .expect("quests")
            .clone();
        let mut quests = attr.as_json().expect("JSON").clone();
        let mut only = [quests.take()];
        let listed = match &mut only {
            [Value::Array(all)] => all.as_mut_slice(),
            one => one.as_mut_slice(),
        };
        let quest = listed
            .iter_mut()
            .find(|quest| quest["key"] == key.as_str())
            .expect("the quest");
        quest["prerequisite"] = json!("open");
        let told = quest["checkpoints"][0]["instructions"]
            .as_str()
            .expect("a text")
            .to_owned();
        let [quests] = only;
        attr.value = mush_core::Attr::json(quests, GOD).value;
        rig.tw
            .world_mut()
            .set_attr(npc, "quest:definition", attr)
            .expect("amended");

        let room = rig.tw.world().get(npc).and_then(|o| o.location);
        let room = room.expect("a room");
        teleport(&mut rig.tw, pilot, room);
        let (offer, _) = command(&mut rig, pilot, &format!("+quest/offer {first}={key}"));
        let token = offer
            .split("+quest/accept ")
            .nth(1)
            .and_then(|rest| rest.split_whitespace().next())
            .unwrap_or_else(|| panic!("{offer}"))
            .trim_end_matches(['.', '`']);
        let (out, queued) = command(&mut rig, pilot, &format!("+quest/accept {token}"));
        assert_eq!(queued.len(), 1, "{out}");
        land_all(&mut rig, &queued);

        assert_eq!(pool(&mut rig.tw, hold, good), need);
        let desk = station_room(&rig.tw, "ceres_port", "room.c05_registry");
        teleport(&mut rig.tw, pilot, desk);
        assert!(told.contains("+market/list shop=assay"), "{told}");
        let board = run(&mut rig.tw, pilot, "+market/list shop=assay");
        let number = board
            .lines()
            .find(|line| line.contains(label))
            .and_then(|line| line.trim_start_matches('#').split_whitespace().next())
            .unwrap_or_else(|| panic!("{board}"));
        let sell = format!("+market/sell <number>={need}");
        assert!(told.contains(&sell), "{told}");
        let (out, queued) = command(&mut rig, pilot, &sell.replace("<number>", number));
        assert_eq!(queued.len(), 1, "{out}");
        land_all(&mut rig, &queued);
        for _ in 0..12 {
            let next = ic_now(&rig.tw) + 61;
            let (_, queued) = advance_to(&mut rig, next);
            land_quietly(&mut rig, &queued);
        }
        teleport(&mut rig.tw, pilot, room);
        for switch in ["check", "finish"] {
            let line = format!("+quest/{switch} {first}={key}");
            assert!(told.contains(&line), "{told}");
            let (out, queued) = command(&mut rig, pilot, &line);
            assert_eq!(queued.len(), 1, "{line}: {out}");
            land_all(&mut rig, &queued);
        }
        for _ in 0..3 {
            let (_, queued) = fire(&mut rig);
            land_quietly(&mut rig, &queued);
        }
        let host = rig.tw.world().module_state::<mush_npc::NpcHostState>();
        let bond = host.expect("the people").relationships.personal(npc, pilot);
        assert_eq!((bond.trust, bond.disposition), (10, 5), "{name}");
    }
    no_refused_writes(&rig.tw);
}

/// **A number counts the first good in its own unit**: a mineral that comes first is counted in
/// cases, in both refusals and in what moves.
#[test]
fn a_part_unload_counts_a_mineral_in_cases() {
    let mut rig = stocked();
    let (pilot, row, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let (hop, hold) = (hopper(&rig.tw, tv), hold_vault(&rig.tw, &row));
    seed_pool(&mut rig, hop, "amber_tar_ore", 4, LotId(9_600));
    seed_pool(&mut rig, hop, "carbon_ore", 3, LotId(9_601));
    let (heard, _) = command(&mut rig, pilot, "+tv/1 unload 5");
    assert!(
        heard.contains("holds only 4 cases of amber tar: +tv/1 unload 4,"),
        "{heard}"
    );
    let _ = act_go(&mut rig, pilot, "+tv/1 unload 2 go");
    let _ = finish(&mut rig, tv, pilot);
    assert_eq!(
        ["amber_tar_ore", "carbon_ore"].map(|good| pool(&mut rig.tw, hop, good)),
        [2, 3]
    );
    assert_eq!(pool(&mut rig.tw, hold, "amber_tar_ore"), 2);
    // A hold of 86 t with 85 t and 9 cases aboard: room for one case.
    seed_pool(&mut rig, hold, "metal_ore", 85, LotId(9_602));
    seed_pool(&mut rig, hold, "star_iron_ore", 7, LotId(9_603));
    let (heard, _) = command(&mut rig, pilot, "+tv/1 unload 2");
    assert!(
        heard.contains("2 do not fit: rig 1 can unload 1 case of amber tar now"),
        "{heard}"
    );
    no_refused_writes(&rig.tw);
}

/// **The sample frame of the three clients**: `site.map` with an odd, a strong and a faint echo, a
/// rig that stands over a question, a mixed hopper, and a find just brought up. It is a real frame:
/// `TACSIM_BLESS=1` writes it, every other run compares it byte for byte.
#[test]
fn the_sample_of_the_echoes_is_the_servers() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let strength = |p: &Pick| truth.echo(p).map(|echo| echo.strength);
    let found = |p: &Pick| {
        truth
            .cores(p)
            .iter()
            .position(|core| truth.lode.find_of(core).is_some())
    };
    let at = pick(&all, "FIND", |p| {
        metal(p)
            && strength(p) == Some(Strength::Strong)
            && found(p).is_some_and(|n| n == 1 && truth.cores(p)[n].sign.is_some())
    });
    let near = |name: &str, wanted: Strength| {
        let mut near: Vec<Pick> = all
            .iter()
            .filter(|p| metal(p) && p.pocket != at.pocket && strength(p) == Some(wanted))
            .cloned()
            .collect();
        near.sort_by_key(|p| {
            (p.stand.0 - at.stand.0)
                .abs()
                .max((p.stand.1 - at.stand.1).abs())
        });
        pick(&near, name, |_| true)
    };
    let (odd, faint) = (near("ODD", Strength::Odd), near("FAINT", Strength::Faint));
    launched(&mut rig, pilot, 1, tv);
    for pocket in [&odd, &faint, &at] {
        let _ = sounded_at(&mut rig, pilot, 1, tv, pocket);
    }
    for _ in 0..2 {
        let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
        let _ = cycle(&mut rig, tv, pilot);
    }
    let frame = map_frame(
        &mut rig,
        pilot,
        json!({ "view": "site", "family": "metals" }),
    );
    let site = &frame["site"];
    // The odd echo stands first, however far it is.
    assert_eq!(site["readings"][0]["target"], json!(odd.addr));
    assert_eq!(
        site["readings"][0]["hint"],
        json!({ "group": null, "strength": "odd", "depth": null, "drilled_t": 0 })
    );
    let legend = frame["legend"].to_string();
    for echo in ["odd echo", "faint echo"] {
        assert!(legend.contains(echo), "{legend}");
    }
    let row = &site["rigs"][0];
    assert!(
        row["ask"]["yes"].is_string() && row["find"]["title"].is_string(),
        "{row}"
    );
    // `tv.status` carries the same question and the same find.
    let events = {
        crate::plans::disconnect(&mut rig.tw, pilot);
        rig.tw.connect(pilot)
    };
    let status = events
        .iter()
        .find_map(|(_, event)| match event {
            OutputEvent::Panel { feed, data, .. } if feed.as_str() == "tv.status" => Some(data),
            _ => None,
        })
        .expect("the rig's status at the login");
    assert_eq!(
        (&status["rig"]["ask"], &status["rig"]["find"]),
        (&row["ask"], &row["find"])
    );
    let text = serde_json::to_string_pretty(&frame).expect("encodes") + "\n";
    bless("site_map_echoes.json", &text);
}
