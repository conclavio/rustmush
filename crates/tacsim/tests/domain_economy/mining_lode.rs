//! **The lode test at Ahuna Flank**: the stories of a hand that takes a pocket one core at a time.
//! The switch is \[tacsim.surface\].trial_site; every other story of `mining.rs` runs with it off.
//! What lies in a pocket is read here from the same pure functions and the same key as the server.

use super::*;

use tacsim::port::tv::MINE_HOLE_CHANGED;
use tacsim::surface::geology::BodyGeology;
use tacsim::surface::lode::{Core, Echo, Hole, Lode, LodeTrial, Sign, Strength};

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
        self.ask(at, OreFamily::Metals, |lode, hole| lode.echo(hole, 0))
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

/// The one line of the question for a core that `tv` is asked about, with its order.
fn asked(row: &Value) -> String {
    format!(
        "{} Go deeper? {}",
        row["ask"]["text"].as_str().expect("a question"),
        row["ask"]["yes"].as_str().expect("an order")
    )
}

fn log_of(rig: &mut Rig, tv: ObjId) -> String {
    let store = store(&rig.tw);
    let Some(tacsim::surface::TvRecState::Present(rec)) = store.tv_rec(tv) else {
        panic!("no projection");
    };
    rec.log.last().expect("a line").text.clone()
}

/// `who` loses the connection and logs in again: what they read.
fn back(rig: &mut Rig, who: ObjId) -> String {
    crate::plans::disconnect(&mut rig.tw, who);
    let events = rig.tw.connect(who);
    said(&rig.tw, &events, who)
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
    // The ores are those that the readings already list, each in its tab.
    assert_eq!(
        (&row["core"], &row["ores"]),
        (&Value::Null, &json!(["metals"]))
    );
    let rested = |rig: &mut Rig| {
        let last = record_of(&mut rig.tw, tv).and_then(|record| record.last);
        last.expect("an outcome").at_ic
    };
    assert_eq!(row["home_ic"], json!(rested(&mut rig) + 86_400));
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
            drilled.contains(&{
                let now = truth.ask(&at, OreFamily::Metals, |lode, hole| lode.echo(hole, held));
                format!("{} metals: {}", at.addr, now.expect("an echo").text())
            }),
            "{drilled}"
        );
        let worth: Vec<u64> = row["contents"]
            .as_array()
            .expect("contents")
            .iter()
            .map(|item| item["worth_cr"].as_u64().expect("a worth"))
            .collect();
        assert!(worth.is_sorted_by(|a, b| a >= b), "{row}");
        assert_eq!(row["core"]["addr"], json!(at.addr));
        let line = row["core"]["line"].as_str().expect("the line of the core");
        assert!(
            line.starts_with(&format!("Rig 1 cored {}: ", at.addr)),
            "{line}"
        );
        assert!(heard.contains(line), "{line} in {heard}");
        assert_eq!(row["core"]["echo"], json!(truth.lode.odd_text(core)));
        // A rig that asks waits 28 days, and one that has nothing to ask a day.
        let days = if core.sign.is_some() { 28 } else { 1 };
        assert_eq!(row["home_ic"], json!(rested(&mut rig) + days * 86_400));
        assert_eq!(row["hopper_worth_cr"], json!(worth.iter().sum::<u64>()));
        match core.sign {
            None => {
                assert_eq!(row["ask"], Value::Null, "nothing is left to ask about");
                let reading = site["readings"]
                    .as_array()
                    .and_then(|rows| rows.iter().find(|row| row["target"] == at.addr.as_str()));
                assert_eq!(reading.expect("it stays listed")["worked_out"], json!(true));
                assert!(heard.contains("is worked out for metal ore."), "{heard}");
            }
            Some(sign) => {
                let (heat, pct) = truth.lode.heat(held);
                let ask = &row["ask"];
                order = format!("+tv/1 mine metals at={}:{held} go", at.addr);
                let question = truth.lode.question(sign, core.odd_below, held);
                // The first question of all says that a pilot may leave.
                let advice = (n == 0).then(|| truth.lode.first_text());
                let text = [Some(question.as_str()), advice]
                    .into_iter()
                    .flatten()
                    .collect::<Vec<_>>()
                    .join(" ");
                assert_eq!(
                    ask,
                    &json!({
                        "addr": at.addr,
                        "sign": sign.word(),
                        "odd_below": core.odd_below,
                        "heat": heat,
                        "crush_pct": pct,
                        "text": text,
                        "question": question,
                        "advice": advice,
                        "full": null,
                        "depth_t": held,
                        "yes": order,
                    })
                );
                let question = format!(
                    "{} Go deeper? {order}",
                    ask["text"].as_str().expect("a text")
                );
                assert!(heard.contains(&question), "{heard}");
                // The sign is said once, and the rig's log keeps it.
                assert_eq!(heard.matches(sign.short().trim_end_matches('.')).count(), 1);
                assert!(log_of(&mut rig, tv).ends_with(sign.short()), "{heard}");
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
    let find = truth.lode.find_of(&core).expect("a find");
    let story = &find.stories[usize::from(find.story(core.story, &[]))];
    let (good, title) = (&find.id, find.title.as_str());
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
    let question = format!("Go deeper? {yes}");
    assert_eq!(heard.matches(&question).count(), 1, "{heard}");
    assert!(heard.contains(&format!("Rig 1 waits for your answer at {}. ", at.addr)));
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

const DAY: i64 = 86_400;

/// Whether `tv` has started for home by itself at `at`, with a fire more for the ground to warm.
fn home_by(rig: &mut Rig, tv: ObjId, at: i64) -> bool {
    let mut tried = false;
    let id = tv.0.to_string();
    for at in [at, at + 60] {
        let (_, queued) = advance_to(rig, at);
        tried |= queued.iter().any(|submit| {
            submit.parameters["by"] == "idle" && submit.parameters["tv"] == id.as_str()
        });
        land_quietly(rig, &queued);
    }
    let record = record_of(&mut rig.tw, tv).expect("the record");
    match record.act {
        Some(act) => {
            assert_eq!(act.kind, ActKind::Recover);
            assert_eq!(act.by, Some(tacsim::surface::plan::ActBy::Idle));
            true
        }
        None => {
            assert!(record.excursion.is_some(), "home before anybody looked");
            assert!(!tried, "the tick asks for no return that is refused");
            false
        }
    }
}

/// The instant of `tv`'s last act, from which it waits.
fn rests_since(rig: &mut Rig, tv: ObjId) -> i64 {
    record_of(&mut rig.tw, tv)
        .and_then(|record| record.idle_since())
        .expect("an act")
}

/// Rig 1 of `pilot` at `at` after one core, with ore left and a full battery.
fn cored(rig: &mut Rig, pilot: ObjId, tv: ObjId, at: &Pick) {
    launched(rig, pilot, 1, tv);
    // A real drive, so that the rig's place outlives a restart.
    let _ = act_go(
        rig,
        pilot,
        &format!("+tv/1 drive {},{} go", at.stand.0, at.stand.1),
    );
    let _ = finish(rig, tv, pilot);
    let _ = act_go(rig, pilot, "+tv/1 sound quiet go");
    let _ = finish(rig, tv, pilot);
    let _ = act_go(rig, pilot, "+tv/1 mine go");
    let _ = cycle(rig, tv, pilot);
    let _ = put_charge(rig, tv, 80_000);
}

/// One act of rig 1, finished.
fn acted(rig: &mut Rig, pilot: ObjId, tv: ObjId, act: &str) {
    let _ = act_go(rig, pilot, &format!("+tv/1 {act} go"));
    let _ = finish(rig, tv, pilot);
}

/// A metal pocket of more than three cores that asks after its first one.
fn asking(all: &[Pick], truth: &Truth) -> Pick {
    pick(all, "ASKS", |p| {
        let cores = truth.cores(p);
        metal(p) && cores.len() > 3 && cores[0].sign.is_some()
    })
}

/// **A scan or a sounding at the hole does not answer the question**, and the rig waits as long as
/// before: 28 IC days from that act. A login tells the question for as long as it waits.
#[test]
fn a_scan_or_a_sounding_leaves_the_rig_waiting_for_the_answer() {
    for act in ["scan", "sound"] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let truth = Truth::of(&rig.tw);
        let at = asking(&picks(&mut rig.tw, AHUNA), &truth);
        cored(&mut rig, pilot, tv, &at);
        let (row, _) = rig_frame(&mut rig, pilot);
        let line = asked(&row);
        acted(&mut rig, pilot, tv, act);
        let since = rests_since(&mut rig, tv);
        let waits = format!("Rig 1 waits for your answer at {}. {line}", at.addr);
        for after in [DAY, DAY + 1_800, 2 * DAY, 27 * DAY, 28 * DAY - 600] {
            assert!(
                !home_by(&mut rig, tv, since + after),
                "{act}: home {after} s after it, with the question open"
            );
            assert_eq!(back(&mut rig, pilot).matches(&waits).count(), 1);
            let (row, _) = rig_frame(&mut rig, pilot);
            assert_eq!(asked(&row), line, "{act}: the question stands");
            // The map says the instant by which the tick goes.
            assert_eq!(row["home_ic"], json!(since + 28 * DAY), "{act}");
        }
        assert!(home_by(&mut rig, tv, since + 28 * DAY), "{act}");
        assert!(!back(&mut rig, pilot).contains("waits for your answer"));
        no_refused_writes(&rig.tw);
    }
}

/// **The start holds to the tick's rule**: an idle return that reaches it a day after a scan, with the
/// question open, is refused, and the one of a rig that nobody asks lands. The tick works the question out
/// once in an IC hour.
#[test]
fn an_idle_return_is_refused_while_the_question_is_open() {
    for asks in [true, false] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let truth = Truth::of(&rig.tw);
        let all = picks(&mut rig.tw, AHUNA);
        let at = asking(&all, &truth);
        cored(&mut rig, pilot, tv, &at);
        if !asks {
            let far = pick(&all, "FAR", |p| metal(p) && p.pocket != at.pocket);
            to_cell(&mut rig, tv, far.stand);
        }
        let (_, queued) = command(&mut rig, pilot, "+tv/1 scan go");
        land_all(&mut rig, &queued);
        let _ = finish(&mut rig, tv, pilot);
        let since = rests_since(&mut rig, tv);
        let (_, tick) = advance_to(&mut rig, since + DAY + 30);
        let record = record_of(&mut rig.tw, tv).expect("the record");
        let ordinal = record.ordinal + 1;
        let mut start = queued[0].clone();
        start.parameters = json!({
            "tv": tv.0.to_string(), "act": "recover", "ordinal": ordinal, "by": "idle",
        });
        start.key = tacsim::surface::act::idle_key(tv, ordinal).expect("a key");
        let cached = tacsim::surface::tick::question_wait_for_tests(rig.tw.world(), tv);
        if asks {
            assert!(!tick.iter().any(|submit| submit.key == start.key));
            let now = ic_now(&rig.tw);
            assert!(
                cached.is_some_and(|(of, until)| of == ordinal - 1 && until == now + 3_600),
                "{cached:?} at {now}"
            );
            let refused = land(&mut rig, &start).expect_err("the pilot is asked");
            assert!(refused.contains("not idle"), "{refused}");
        } else {
            assert_eq!(cached, None);
            land(&mut rig, &start).expect("nobody is asked");
        }
        let act = record_of(&mut rig.tw, tv).and_then(|record| record.act);
        assert_eq!(act.is_some(), !asks);
    }
}

/// **The wait goes with the hole.** A rig that comes back to it from the ship is asked again and waits
/// for 28 IC days; once it drives off, nothing is asked and it waits for one.
#[test]
fn a_rig_waits_at_the_hole_and_not_beside_it() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let at = asking(&all, &truth);
    let far = pick(&all, "FAR", |p| metal(p) && p.pocket != at.pocket);
    cored(&mut rig, pilot, tv, &at);
    recovered(&mut rig, pilot, tv);
    launched(&mut rig, pilot, 1, tv);
    acted(
        &mut rig,
        pilot,
        tv,
        &format!("drive {},{}", at.stand.0, at.stand.1),
    );
    let since = rests_since(&mut rig, tv);
    for days in [1, 20] {
        assert!(!home_by(&mut rig, tv, since + days * DAY), "{days} days");
    }
    let _ = put_charge(&mut rig, tv, 80_000);
    acted(
        &mut rig,
        pilot,
        tv,
        &format!("drive {},{}", far.stand.0, far.stand.1),
    );
    let (row, _) = rig_frame(&mut rig, pilot);
    assert_eq!(row["ask"], Value::Null);
    let since = rests_since(&mut rig, tv);
    assert!(!home_by(&mut rig, tv, since + DAY - 600));
    assert!(home_by(&mut rig, tv, since + DAY));
    no_refused_writes(&rig.tw);
}

/// **Another pilot's core ends the question, and with it the long wait**, at most an IC hour later
/// when the rig waited already. A rig whose own last act was the core waits 28 IC days all the same,
/// as it always did.
#[test]
fn another_pilots_core_ends_the_wait_of_a_rig_that_only_looked() {
    for looked in [true, false] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let (rival, _, rival_tvs) = on_pad_as(&mut rig, "Other", 2, "Tally Moth", 1);
        let truth = Truth::of(&rig.tw);
        let at = asking(&picks(&mut rig.tw, AHUNA), &truth);
        cored(&mut rig, pilot, tv, &at);
        if looked {
            acted(&mut rig, pilot, tv, "scan");
        }
        let since = rests_since(&mut rig, tv);
        launched(&mut rig, rival, 1, rival_tvs[0]);
        let _ = sounded_at(&mut rig, rival, 1, rival_tvs[0], &at);
        assert!(!home_by(&mut rig, tv, since + DAY), "asked");
        let _ = act_go(&mut rig, rival, "+tv/1 mine metals go");
        let _ = cycle(&mut rig, rival_tvs[0], rival);
        let (row, _) = rig_frame(&mut rig, pilot);
        assert_eq!(row["ask"]["yes"], Value::Null, "nothing to answer");
        assert!(!back(&mut rig, pilot).contains("waits for your answer"));
        assert_eq!(
            home_by(&mut rig, tv, since + DAY + 3_660),
            looked,
            "an IC hour after the tick asked last; looked: {looked}"
        );
        if !looked {
            assert!(!home_by(&mut rig, tv, since + 28 * DAY - 600));
            assert!(home_by(&mut rig, tv, since + 28 * DAY));
        }
        no_refused_writes(&rig.tw);
    }
}

/// **While another pilot drills the hole there is nothing to answer**, so a rig whose day is over
/// by then goes home.
#[test]
fn a_rig_does_not_wait_beside_another_pilots_drill() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let (rival, _, rival_tvs) = on_pad_as(&mut rig, "Other", 2, "Tally Moth", 1);
    let truth = Truth::of(&rig.tw);
    let at = asking(&picks(&mut rig.tw, AHUNA), &truth);
    cored(&mut rig, pilot, tv, &at);
    acted(&mut rig, pilot, tv, "scan");
    let since = rests_since(&mut rig, tv);
    launched(&mut rig, rival, 1, rival_tvs[0]);
    let _ = sounded_at(&mut rig, rival, 1, rival_tvs[0], &at);
    assert!(!home_by(&mut rig, tv, since + DAY - 300));
    let _ = act_go(&mut rig, rival, "+tv/1 mine metals go");
    let (row, _) = rig_frame(&mut rig, pilot);
    assert_eq!(
        (&row["ask"]["text"], &row["ask"]["yes"]),
        (&json!("Someone else has drilled here since."), &Value::Null)
    );
    assert!(home_by(&mut rig, tv, since + DAY));
    assert!(run_of(&mut rig.tw, rival_tvs[0]).is_some(), "it drills yet");
}

/// **A restart forgets no question, and the switch ends it.** With the trial off nothing is asked: a
/// rig that scanned last waits for a day. One whose last act was the core keeps its 28 IC days.
#[test]
fn a_restart_keeps_the_wait_and_the_switch_ends_it() {
    for (lode, scanned, days) in [(true, true, 28), (false, true, 1), (false, false, 28)] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let truth = Truth::of(&rig.tw);
        let at = asking(&picks(&mut rig.tw, AHUNA), &truth);
        cored(&mut rig, pilot, tv, &at);
        if scanned {
            acted(&mut rig, pilot, tv, "scan");
        }
        let since = rests_since(&mut rig, tv);
        let _ = to_ic(&mut rig, since + DAY - 600);
        rig.roster.lode = lode;
        // Nobody warms the ground: the first fires after the restart find it cold.
        let mut rig = reboot(rig, &[pilot]);
        if days > 1 {
            assert!(!home_by(&mut rig, tv, since + DAY), "{lode} {scanned}");
            assert!(!home_by(&mut rig, tv, since + days * DAY - 600));
        }
        warm(&mut rig, AHUNA);
        assert!(
            home_by(&mut rig, tv, since + days * DAY),
            "{lode} {scanned}"
        );
        no_refused_writes(&rig.tw);
    }
}

/// **Without the geology key the rig's notes say whether there was a question**: the rig that took the core
/// keeps its 28 IC days at the hole. The same pilot's other rig beside it, which was never asked, comes home
/// after a day, and so does a rig that drove off the hole or whose hole another pilot has drilled since.
#[test]
fn a_restart_without_the_key_keeps_only_a_wait_that_was_asked() {
    for (case, days) in [("asked", 28), ("drove off", 1), ("drilled since", 1)] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 2);
        let (tv, other) = (tvs[0], tvs[1]);
        let (rival, _, rival_tvs) = on_pad_as(&mut rig, "Other", 2, "Tally Moth", 1);
        let truth = Truth::of(&rig.tw);
        let all = picks(&mut rig.tw, AHUNA);
        let at = asking(&all, &truth);
        cored(&mut rig, pilot, tv, &at);
        if case == "drove off" {
            let far = pick(&all, "FAR", |p| metal(p) && p.pocket != at.pocket);
            let drive = format!("drive {},{}", far.stand.0, far.stand.1);
            acted(&mut rig, pilot, tv, &drive);
        }
        if case == "drilled since" {
            launched(&mut rig, rival, 1, rival_tvs[0]);
            let _ = sounded_at(&mut rig, rival, 1, rival_tvs[0], &at);
            let _ = act_go(&mut rig, rival, "+tv/1 mine metals go");
            let _ = cycle(&mut rig, rival_tvs[0], rival);
        }
        acted(&mut rig, pilot, tv, "scan");
        let since = rests_since(&mut rig, tv);
        let mut beside = None;
        if case == "asked" {
            launched(&mut rig, pilot, 2, other);
            let drive = format!("+tv/2 drive {},{} go", at.stand.0, at.stand.1);
            let _ = act_go(&mut rig, pilot, &drive);
            let _ = finish(&mut rig, other, pilot);
            beside = Some(rests_since(&mut rig, other));
        }
        let _ = to_ic(&mut rig, since + DAY - 600);
        rig.roster.keyless = true;
        let mut rig = reboot(rig, &[pilot]);
        let (row, _) = rig_frame(&mut rig, pilot);
        assert_eq!(row["ask"], Value::Null, "{case}: nobody can be told it");
        if let Some(beside) = beside {
            assert!(!home_by(&mut rig, tv, since + DAY), "{case}");
            assert!(home_by(&mut rig, other, beside + DAY), "never asked");
        }
        assert!(
            !home_by(&mut rig, tv, since + days * DAY - 300),
            "{case}: early"
        );
        assert!(home_by(&mut rig, tv, since + days * DAY), "{case}: late");
        no_refused_writes(&rig.tw);
    }
}

/// **The last core of a hole asks nothing**: the rig comes home after a day, and after a scan too.
#[test]
fn a_rig_at_a_hole_that_is_done_waits_for_a_day() {
    for scanned in [false, true] {
        let mut rig = trial();
        let (pilot, _, tvs) = on_pad(&mut rig, 1);
        let tv = tvs[0];
        let truth = Truth::of(&rig.tw);
        let at = pick(&picks(&mut rig.tw, AHUNA), "DONE", |p| {
            metal(p) && truth.cores(p).len() == 2
        });
        cored(&mut rig, pilot, tv, &at);
        let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
        let _ = cycle(&mut rig, tv, pilot);
        let _ = put_charge(&mut rig, tv, 80_000);
        if scanned {
            acted(&mut rig, pilot, tv, "scan");
        }
        let (row, _) = rig_frame(&mut rig, pilot);
        assert_eq!(row["ask"], Value::Null);
        let since = rests_since(&mut rig, tv);
        assert!(!home_by(&mut rig, tv, since + DAY - 600));
        assert!(home_by(&mut rig, tv, since + DAY), "{scanned}");
        no_refused_writes(&rig.tw);
    }
}

/// **A sign holds until somebody drills there again.** Its pilot hears it with the odds at a login,
/// in `+tv/1`, and when the rig comes back from the ship with an empty hopper: in the frame, so on
/// every client's button, and in the preview. Another pilot at the same hole reads the odds alone, and
/// after their core the first pilot does too.
#[test]
#[allow(clippy::too_many_lines)]
fn a_pilot_who_comes_back_to_a_hole_decides_on_what_they_heard() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let (rival, _, rival_tvs) = on_pad_as(&mut rig, "Other", 2, "Tally Moth", 1);
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let at = pick(&all, "BACK", |p| {
        let cores = truth.cores(p);
        metal(p) && cores.len() > 2 && !matches!(cores[0].sign, None | Some(Sign::None))
    });
    let core = truth.cores(&at)[0].clone();
    let sign = core.sign.expect("a sign");
    launched(&mut rig, pilot, 1, tv);
    let _ = sounded_at(&mut rig, pilot, 1, tv, &at);
    let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
    let _ = cycle(&mut rig, tv, pilot);
    let question = truth.lode.question(sign, core.odd_below, core.tonnes);
    let (row, _) = rig_frame(&mut rig, pilot);
    let line = asked(&row);
    assert!(line.starts_with(&question), "{line}");
    let waits = format!("Rig 1 waits for your answer at {}. {line}", at.addr);
    assert_eq!(back(&mut rig, pilot).matches(&waits).count(), 1);
    warm(&mut rig, AHUNA);
    let status = run(&mut rig.tw, pilot, "+tv/1");
    let cored = status.find(&format!("Rig 1 cored {}: ", at.addr));
    let (asks, hopper) = (status.find(&line), status.find("In the hopper: "));
    assert!(
        cored.is_some() && cored < asks && asks < hopper,
        "the core, the question and the hopper: {status}"
    );
    assert!(status.contains("1 t of metal ore") || status.contains("2 t of metal ore"));
    assert!(!run(&mut rig.tw, pilot, "+tv").contains("Go deeper?"));

    recovered(&mut rig, pilot, tv);
    assert!(!run(&mut rig.tw, pilot, "+tv/1").contains("Go deeper?"));
    assert!(!back(&mut rig, pilot).contains("waits for your answer"));
    launched(&mut rig, pilot, 1, tv);
    let to = format!("+tv/1 drive {},{} go", at.stand.0, at.stand.1);
    let _ = act_go(&mut rig, pilot, &to);
    let heard = finish(&mut rig, tv, pilot);
    let arrived = heard.find(&format!("Rig 1 arrives at {}", at.addr));
    assert!(
        arrived.is_some() && arrived < heard.find(&line),
        "the drive back ends with the question: {heard}"
    );
    assert!(!log_of(&mut rig, tv).contains("Go deeper?"));
    let (row, _) = rig_frame(&mut rig, pilot);
    assert_eq!(asked(&row), line);
    let (preview, _) = command(&mut rig, pilot, "+tv/1 mine metals");
    assert!(preview.contains(&question), "{preview}");

    // Another pilot sounds the hole. The sign is not theirs to read.
    let far = pick(&all, "FAR", |p| metal(p) && p.pocket != at.pocket);
    to_cell(&mut rig, tv, far.stand);
    launched(&mut rig, rival, 1, rival_tvs[0]);
    let _ = sounded_at(&mut rig, rival, 1, rival_tvs[0], &at);
    let (row, _) = rig_frame(&mut rig, rival);
    assert_eq!(row["ask"], Value::Null);
    let (preview, _) = command(&mut rig, rival, "+tv/1 mine metals");
    let heat = truth.lode.heat_text(core.tonnes);
    assert!(preview.contains(&heat), "{preview}");
    assert!(!preview.contains(&question), "{preview}");
    let _ = act_go(&mut rig, rival, "+tv/1 mine metals go");
    let _ = cycle(&mut rig, rival_tvs[0], rival);
    to_cell(&mut rig, rival_tvs[0], far.stand);
    to_cell(&mut rig, tv, at.stand);
    let (row, _) = rig_frame(&mut rig, pilot);
    assert_eq!(row["ask"], Value::Null, "the hole is another one now");
    let (preview, _) = command(&mut rig, pilot, "+tv/1 mine metals");
    let second = &truth.cores(&at)[1];
    let heat = truth.lode.heat_text(second.from_t + second.tonnes);
    assert!(preview.contains(&heat), "{preview}");
    no_refused_writes(&rig.tw);
}

/// **The question stands at the rig that took the last core.** The pilot's other rig in the same hole has
/// none, not while the first one drills nor after it, and no rig calls the pilot somebody else.
#[test]
fn only_the_rig_of_the_last_core_asks() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 2);
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let at = pick(&all, "TWO", |p| metal(p) && truth.cores(p).len() > 3);
    launched(&mut rig, pilot, 1, tvs[0]);
    launched(&mut rig, pilot, 2, tvs[1]);
    let _ = sounded_at(&mut rig, pilot, 1, tvs[0], &at);
    to_cell(&mut rig, tvs[1], at.stand);
    let asks = |rig: &mut Rig| -> [bool; 2] {
        let frame = map_frame(rig, pilot, json!({ "view": "site", "family": "metals" }));
        let status = ["+tv/1", "+tv/2"]
            .map(|line| run(&mut rig.tw, pilot, line))
            .concat();
        let all = format!("{frame}{status}");
        assert!(!all.contains("Someone else"), "{all}");
        [0, 1].map(|n| frame["site"]["rigs"][n]["ask"]["yes"].is_string())
    };
    assert_eq!(asks(&mut rig), [false, false]);
    for (slot, tv, answers) in [
        (1, tvs[0], [true, false]),
        (1, tvs[0], [true, false]),
        (2, tvs[1], [false, true]),
    ] {
        let _ = act_go(&mut rig, pilot, &format!("+tv/{slot} mine metals go"));
        assert_eq!(asks(&mut rig), [false, false], "rig {slot} drills");
        let _ = cycle(&mut rig, tv, pilot);
        assert_eq!(asks(&mut rig), answers, "after the core of rig {slot}");
    }
}

/// **An odd echo whose cause is up is a hole like any other one**: it reads as its family and depth
/// with the tonnes, has no star and no first place, for its pilot and for every other one who sounded
/// it. The typed map names the family once, and its legend has no digits.
#[test]
fn an_odd_echo_loses_its_star_with_its_cause() {
    let mut rig = trial();
    let (pilot, pilot_row, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let (rival, _, rival_tvs) = on_pad_as(&mut rig, "Other", 2, "Tally Moth", 1);
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let cause = |p: &Pick| truth.cores(p).iter().position(|core| !core.odd_below);
    let at = pick(&all, "ODD", |p| {
        metal(p)
            && truth
                .echo(p)
                .is_some_and(|echo| echo.strength == Strength::Odd)
            && cause(p).is_some_and(|n| (1..=2).contains(&n) && truth.cores(p).len() > n + 1)
    });
    launched(&mut rig, rival, 1, rival_tvs[0]);
    let _ = sounded_at(&mut rig, rival, 1, rival_tvs[0], &at);
    recovered(&mut rig, rival, rival_tvs[0]);
    let (away, away_row, away_tvs) = on_pad_as(&mut rig, "Third", 3, "Long Way", 1);
    launched(&mut rig, away, 1, away_tvs[0]);
    let _ = sounded_at(&mut rig, away, 1, away_tvs[0], &at);
    recovered(&mut rig, away, away_tvs[0]);
    let ticket = file_and_launch(&mut rig, away, ObjId(away_row.hull), "+ship/undock ceres");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    launched(&mut rig, pilot, 1, tv);
    let _ = sounded_at(&mut rig, pilot, 1, tv, &at);
    let row_of = |site: &Value| {
        let rows = site["readings"].as_array().expect("readings").clone();
        let n = rows
            .iter()
            .position(|row| row["target"] == at.addr.as_str());
        (n, n.map(|n| rows[n].clone()))
    };
    for core in truth.cores(&at) {
        for who in [pilot, rival] {
            let (_, site) = rig_frame(&mut rig, who);
            let (n, row) = row_of(&site);
            let row = row.expect("the odd echo stands before the cut");
            assert_eq!((n, &row["hint"]["strength"]), (Some(0), &json!("odd")));
            assert!(site["print"].to_string().contains(" odd echo, no match"));
        }
        let _ = act_go(&mut rig, pilot, "+tv/1 mine metals go");
        let _ = cycle(&mut rig, tv, pilot);
        if core.odd_below {
            continue;
        }
        let held = core.from_t + core.tonnes;
        let echo = truth.ask(&at, OreFamily::Metals, |lode, hole| lode.echo(hole, held));
        let echo = echo.expect("an echo");
        for who in [pilot, rival] {
            let frame = map_frame(&mut rig, who, json!({ "view": "site", "family": "metals" }));
            let (_, row) = row_of(&frame["site"]);
            assert!(!frame["site"]["readings"].to_string().contains("no match"));
            let legend = frame["legend"].to_string();
            assert!(!legend.contains("odd echo") && !legend.contains("t a cycle"));
            if let Some(row) = row {
                assert_eq!(
                    row["text"],
                    json!(format!("{} metals: {}", at.addr, echo.text()))
                );
                assert_eq!(row["hint"]["group"], json!(echo.group.word()));
                assert_eq!(row["hint"]["drilled_t"], json!(held));
            }
        }
        break;
    }
    let status = run(&mut rig.tw, pilot, "+tv");
    assert!(!status.contains("no match"), "{status}");
    // From the port at Ceres nobody learns that somebody was there.
    let chart = run(&mut rig.tw, away, "+chart/ground ceres");
    let odd = format!("Your best reading: {} metals: odd echo, no match.", at.addr);
    assert!(chart.contains(&odd), "{chart}");
    let chart = run(&mut rig.tw, pilot, "+chart/ground ceres");
    assert!(chart.contains("Your best reading: ") && !chart.contains("no match"));
    let map = run(&mut rig.tw, pilot, "+tv/1/map site metals");
    let readings = map
        .split("Readings, metals: ")
        .nth(1)
        .expect("the readings");
    assert!(!readings.contains("metals: "), "{map}");
    assert!(
        !map.contains("t a cycle") && map.contains("+ other family"),
        "{map}"
    );
    // Many cores later, and from Ceres, the hole is still not the best one.
    let holes: Vec<&Pick> = all
        .iter()
        .filter(|p| metal(p) && p.pocket != at.pocket && truth.cores(p).len() > 1)
        .take(14)
        .collect();
    assert_eq!(holes.len(), 14);
    for (n, hole) in holes.into_iter().enumerate() {
        if n % 3 == 0 {
            recovered(&mut rig, pilot, tv);
            launched(&mut rig, pilot, 1, tv);
        }
        to_cell(&mut rig, tv, hole.stand);
        let _ = act_go(&mut rig, pilot, "+tv/1 mine metals go");
        let _ = cycle(&mut rig, tv, pilot);
    }
    recovered(&mut rig, pilot, tv);
    let hull = ObjId(pilot_row.hull);
    let ticket = file_and_launch(&mut rig, pilot, hull, "+ship/undock ceres");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    let chart = run(&mut rig.tw, pilot, "+chart/ground ceres");
    assert!(
        chart.contains("Your best reading: ") && !chart.contains("no match"),
        "{chart}"
    );
    no_refused_writes(&rig.tw);
}

/// **Two finds of one kind never tell one story**, also when the ground alone would, and from two rigs
/// of one pilot: in the words, in the frame, and after a login.
#[test]
fn the_next_find_of_a_kind_has_another_story() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 2);
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let ores = [
        (OreFamily::Metals, "metals"),
        (OreFamily::Volatiles, "volatiles"),
        (OreFamily::CarbonFeedstock, "carbon"),
    ];
    let finds: Vec<(Pick, CanonicalId, u8, Core, &str)> = all
        .iter()
        .filter(|p| p.footing != Footing::Rock)
        .flat_map(|p| ores.map(|(family, word)| (p, family, word)))
        .filter_map(|(p, family, word)| {
            let core = truth.ask(p, family, Lode::cores).into_iter().next()?;
            let find = truth.lode.find_of(&core)?;
            let story = find.story(core.story, &[]);
            Some((p.clone(), find.id.clone(), story, core, word))
        })
        .collect();
    let pair = finds.iter().enumerate().find_map(|(n, one)| {
        let twin = finds[n + 1..]
            .iter()
            .find(|two| (&two.1, two.2) == (&one.1, one.2) && two.0.pocket != one.0.pocket)?;
        Some([one.clone(), twin.clone()])
    });
    let pair = pair.expect("two finds with one draw");
    let mut told: Vec<Value> = Vec::new();
    for (n, (at, good, _, core, word)) in pair.iter().enumerate() {
        let (slot, tv) = (u8::try_from(n + 1).expect("a slot"), tvs[n]);
        launched(&mut rig, pilot, slot, tv);
        let _ = sounded_at(&mut rig, pilot, slot, tv, at);
        let _ = act_go(&mut rig, pilot, &format!("+tv/{slot} mine {word} go"));
        let (heard, _) = cycle(&mut rig, tv, pilot);
        let frame = map_frame(
            &mut rig,
            pilot,
            json!({ "view": "site", "family": "metals" }),
        );
        let find = frame["site"]["rigs"][n]["find"].clone();
        assert_eq!(find["good"], json!(good.as_str()));
        for line in find["lines"].as_array().expect("a story") {
            assert!(heard.contains(line.as_str().expect("a line")), "{heard}");
        }
        let stories = &truth.lode.find_of(core).expect("a find").stories;
        assert!(stories.iter().any(|story| json!(story) == find["lines"]));
        told.push(find["lines"].clone());
    }
    assert_ne!(told[0], told[1]);
    let status = run(&mut rig.tw, pilot, "+tv/1");
    let first = told[0][0].as_str().expect("a line");
    assert!(
        status.contains(first),
        "the first one keeps its story: {status}"
    );
    no_refused_writes(&rig.tw);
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
        let store = store(&rig.tw);
        let Some(tacsim::surface::TvRecState::Present(rec)) = store.tv_rec(tv) else {
            panic!("no projection");
        };
        let notes = serde_json::to_value(&rec.core_notes).expect("the notes");
        if lode {
            // A cycle that is no core, like those of a plan, leaves its depth in the notes too.
            let left = json!([[at.pocket.0, at.pocket.1, "metals", run.class_t]]);
            assert_eq!(notes, json!({ "left": left }));
        } else {
            assert_eq!(notes, Value::Null);
        }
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
        [
            "2 cases of penny copper",
            "1 t of metal ore",
            "2 sealed crates"
        ]
        .iter()
        .all(|words| preview.contains(words)),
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
    // One core of that grade can have so many cases of it: `cases_by_rank` of the table.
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
                    .is_some_and(|core| {
                        let group = truth.ask(p, family, |lode, hole| lode.echo(hole, 0));
                        let group = group.expect("an echo").group;
                        let cases = truth.lode.cases(core, group);
                        core.grade.word() == grade
                            && cases
                                .iter()
                                .any(|(id, n)| id.as_str() == good && *n == need)
                    })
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
    for key in ["ask", "find", "core", "home_ic"] {
        assert!(!row[key].is_null(), "{key} in {row}");
        assert_eq!(status["rig"][key], row[key], "{key}");
    }
    let text = serde_json::to_string_pretty(&frame).expect("encodes") + "\n";
    bless("site_map_echoes.json", &text);
    // What a client has while the player looks at the rig: the ground around it, and its status.
    let drive = map_frame(
        &mut rig,
        pilot,
        json!({ "view": "drive", "rig": 1, "family": "metals" }),
    );
    assert_eq!(drive["site"]["rigs"][0]["ask"], row["ask"]);
    let sample = json!({ "ask": drive, "ask_status": status });
    let text = serde_json::to_string_pretty(&sample).expect("encodes") + "\n";
    bless("ground_trial.json", &text);
}

/// **A hopper with too little room for a core says so in a part of its own**, and the question stands.
#[test]
fn a_full_hopper_keeps_the_question_and_says_why_there_is_no_order() {
    let mut rig = trial();
    let (pilot, _, tvs) = on_pad(&mut rig, 1);
    let tv = tvs[0];
    let truth = Truth::of(&rig.tw);
    let all = picks(&mut rig.tw, AHUNA);
    let at = pick(&all, "FULL", |p| metal(p) && truth.cores(p).len() > 2);
    launched(&mut rig, pilot, 1, tv);
    let _ = sounded_at(&mut rig, pilot, 1, tv, &at);
    let _ = act_go(&mut rig, pilot, "+tv/1 mine go");
    let _ = cycle(&mut rig, tv, pilot);
    let vault = hopper(&rig.tw, tv);
    seed_pool(&mut rig, vault, "ice_ore", 8, LotId(9_001));
    let (row, _) = rig_frame(&mut rig, pilot);
    let ask = &row["ask"];
    let part = |key: &str| ask[key].as_str().expect(key).to_owned();
    assert_eq!(ask["yes"], Value::Null, "{ask}");
    assert!(part("full").starts_with("The hopper has less than 3 t of room"));
    assert_eq!(
        part("text"),
        [part("question"), part("advice"), part("full")].join(" ")
    );
}

/// **What a client knows of an ordinary site**: which ores the pocket under the rig has for its reader,
/// when the rig comes home, which pocket is worked out, and which blocks a plan may name. That last list
/// is held to the plan's own compiler, letter by letter.
#[test]
#[allow(clippy::too_many_lines)]
fn the_map_says_what_the_reader_of_a_site_may_do_there() {
    let mut rig = stocked();
    let (pilot, _, tvs) = on_pad(&mut rig, 2);
    let tv = tvs[0];
    let all = picks(&mut rig.tw, AHUNA);
    let fair = fair7(&all);
    let barren = pick(&all, "BARREN", |p| {
        p.footing != Footing::Rock && p.families() == 0
    });
    let drive = |rig: &mut Rig| {
        let args = json!({ "view": "drive", "rig": 1, "family": "metals" });
        map_frame(rig, pilot, args)
    };
    let row_of = |frame: &Value, n: usize| frame["site"]["rigs"][n].clone();
    let status = |rig: &mut Rig| {
        crate::plans::disconnect(&mut rig.tw, pilot);
        let events = rig.tw.connect(pilot);
        let found = events.into_iter().find_map(|(_, event)| match event {
            OutputEvent::Panel { feed, data, .. } if feed.as_str() == "tv.status" => Some(data),
            _ => None,
        });
        found.expect("the rig's status at the login")
    };
    // On the ramp: the status has it out on this site, and the map has no cell for it yet.
    let _ = act_go(&mut rig, pilot, "+tv/1 launch go");
    let (_, queued) = fire(&mut rig);
    land_all(&mut rig, &queued);
    let (ramp, ramp_status) = (drive(&mut rig), status(&mut rig));
    assert_eq!(
        (&ramp_status["rig"]["state"], &ramp_status["rig"]["site"]),
        (&json!("out"), &json!(AHUNA))
    );
    for doing in [&row_of(&ramp, 0)["doing"], &ramp_status["rig"]["doing"]] {
        assert_eq!(doing["kind"], json!("launch"));
    }
    assert_eq!(row_of(&ramp, 0)["cell"], Value::Null);
    let _ = finish(&mut rig, tv, pilot);
    // Nothing read: no list, and no block for a plan.
    to_cell(&mut rig, tv, barren.stand);
    let frame = drive(&mut rig);
    assert_eq!(
        row_of(&frame, 0)["ores"],
        Value::Null,
        "never the ground's truth"
    );
    assert_eq!(frame["site"]["read_blocks"], json!([]));
    // The rig in the bay waits for nobody.
    assert_eq!(
        (&row_of(&frame, 1)["home_ic"], &row_of(&frame, 1)["ores"]),
        (&Value::Null, &Value::Null)
    );
    let _ = sounded_at(&mut rig, pilot, 1, tv, &barren);
    assert_eq!(
        row_of(&drive(&mut rig), 0)["ores"],
        json!([]),
        "read, and barren"
    );
    let _ = sounded_at(&mut rig, pilot, 1, tv, &fair);
    // A scan alone opens a block too.
    let far = pick(&all, "ANOTHER BLOCK", |p| {
        p.footing != Footing::Rock && p.letter() != fair.letter() && p.letter() != barren.letter()
    });
    to_cell(&mut rig, tv, far.stand);
    let _ = act_go(&mut rig, pilot, "+tv/1 scan go");
    let _ = finish(&mut rig, tv, pilot);
    to_cell(&mut rig, tv, fair.stand);
    let rest = drive(&mut rig);
    let last = record_of(&mut rig.tw, tv).and_then(|record| record.last);
    let home = last.expect("an outcome").at_ic + 86_400;
    assert_eq!(
        (&row_of(&rest, 0)["ores"], &row_of(&rest, 0)["home_ic"]),
        (&json!(["metals"]), &json!(home))
    );
    let blocks: Vec<String> =
        serde_json::from_value(rest["site"]["read_blocks"].clone()).expect("letters");
    assert!(blocks.is_sorted() && blocks.len() > 1, "{blocks:?}");
    for letter in 'A'..='P' {
        let (out, queued) = command(&mut rig, pilot, &format!("+tv/1 plan {letter}"));
        assert!(queued.is_empty());
        let unread = out.contains(&format!("{letter}: You have no reading there."));
        assert_ne!(
            unread,
            blocks.contains(&letter.to_string()),
            "{letter}: {out}"
        );
    }
    let whole = map_frame(
        &mut rig,
        pilot,
        json!({ "view": "site", "family": "metals" }),
    );
    assert_eq!(whole["site"]["read_blocks"], rest["site"]["read_blocks"]);

    let _ = act_go(&mut rig, pilot, "+tv/1 mine metals go");
    // The next fire tells the run: its pocket, its ore, and whether it stops.
    let (_, queued) = fire(&mut rig);
    land_all(&mut rig, &queued);
    let run = drive(&mut rig);
    let run_status = status(&mut rig);
    let told = &row_of(&run, 0)["run"];
    assert_eq!(
        (&told["addr"], &told["ore"], &told["stop"]),
        (&json!(fair.addr), &json!("metal ore"), &json!(false)),
        "{told}"
    );
    assert_eq!(run_status["rig"]["run"]["addr"], told["addr"]);
    for key in [&row_of(&run, 0)["home_ic"], &run_status["rig"]["home_ic"]] {
        assert_eq!(key, &Value::Null, "it works");
    }
    warm(&mut rig, AHUNA);
    while run_of(&mut rig.tw, tv).is_some() {
        let _ = cycle(&mut rig, tv, pilot);
    }
    let ended = drive(&mut rig);
    let readings = ended["site"]["readings"].as_array().expect("readings");
    for reading in readings {
        let out = reading["target"] == fair.addr.as_str();
        let said = reading.get("worked_out");
        assert_eq!(said, out.then_some(&json!(true)), "{reading}");
    }
    // A live plan holds the rig, so nobody says that it comes home.
    let next = readings
        .iter()
        .filter(|row| row.get("worked_out").is_none())
        .filter_map(|row| row["target"].as_str())
        .filter(|target| target.ends_with(|last: char| last.is_ascii_digit()))
        .take(2)
        .collect::<Vec<_>>()
        .join(",");
    let other = blocks
        .iter()
        .find(|letter| !next.contains(letter.as_str()))
        .expect("a block with none of those pockets");
    let line = format!("+tv/1 plan {next},{other} family=metals go");
    let (out, queued) = command(&mut rig, pilot, &line);
    land_all(&mut rig, &queued);
    let plan = drive(&mut rig);
    assert_eq!(
        row_of(&plan, 0)["plan"]["state"],
        json!("live"),
        "{line}: {out}"
    );
    assert_eq!(row_of(&plan, 0)["home_ic"], Value::Null);
    let sample = json!({
        "ramp": ramp, "ramp_status": ramp_status, "rest": rest, "whole": whole, "run": run, "run_status": run_status, "ended": ended, "plan": plan,
    });
    let text = serde_json::to_string_pretty(&sample).expect("encodes") + "\n";
    bless("ground_site.json", &text);
}

/// **A rig that never comes home by itself has no hour for it**: one that cannot drive lies there until
/// it is towed, and one that a field crew works waits for them. The tick asks the same function.
#[test]
fn a_rig_that_never_comes_home_by_itself_says_no_hour() {
    use tacsim::detachment::sortie::{FlightKey, OperationId, SurfaceCrew};
    let mut rig = stocked();
    let (pilot, _, tvs) = on_pad(&mut rig, 2);
    for (slot, tv) in [(1, tvs[0]), (2, tvs[1])] {
        launched(&mut rig, pilot, slot, tv);
    }
    let home = |rig: &mut Rig, n: usize| {
        let args = json!({ "view": "drive", "rig": 1, "family": "metals" });
        map_frame(rig, pilot, args)["site"]["rigs"][n]["home_ic"].clone()
    };
    assert!(home(&mut rig, 0).is_i64() && home(&mut rig, 1).is_i64());
    let mut crewed = record_of(&mut rig.tw, tvs[1]).expect("its record");
    // The flight of the crew has the epoch of the hull, and no sortie of this pilot.
    crewed.sortie = None;
    crewed.field_crew = Some(Box::new(SurfaceCrew {
        operation: OperationId {
            organizer: pilot,
            draft: mush_tactics::detachment::planning::PlanId(1),
            activation: 1,
        },
        flight: FlightKey {
            unit: tvs[1],
            ordinal: 1,
        },
        operator: pilot,
        principal: pilot,
    }));
    put_record(&mut rig, crewed);
    let condition = mush_tactics::UnitMutationPlan::new(
        vec![mush_tactics::UnitMutationOp::SetComponentCondition {
            component: mush_tactics::unit::ComponentId::new("power").expect("an id"),
            condition: mush_tactics::ConditionId::new("destroyed").expect("a condition"),
        }],
        None,
        Some(SmolStr::new_static("test:no-power")),
    )
    .expect("a plan");
    {
        let mut out = mush_core::Outbox::new();
        let engine = rig.tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(SmolStr::new(tacsim::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        mush_tactics::module::apply_plan(&mut ctx, tvs[0], &condition).expect("applied");
    }
    assert_eq!(
        (home(&mut rig, 0), home(&mut rig, 1)),
        (Value::Null, Value::Null)
    );
}
