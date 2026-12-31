use std::collections::BTreeSet;

use mush_core::GeologySecret;
use serde_json::{Value, json};

use super::*;
use crate::definitions::goods::goods_table;
use crate::surface::geology::{GeologyTable, Word};

type R<T = ()> = Result<T, Box<dyn std::error::Error>>;

const ROOM_T: u32 = 3;

fn trial(table: Option<String>) -> LodeTrial {
    LodeTrial {
        site: "ahuna_port".to_owned(),
        table,
    }
}

fn shipped() -> Result<Lode, String> {
    let goods = goods_table().map_err(|error| error.to_string())?;
    Lode::load(&trial(None), &goods, ROOM_T)
}

/// A body with any table: only its name and its lattice enter a draw here.
fn body() -> R<BodyGeology> {
    let province = |_| (Word::Lean, 1_000);
    let wire = crate::surface::geology::GeologyTableWire {
        province: OreFamily::ALL
            .map(|family| (family, [province(family)].into()))
            .into(),
        field: Word::ALL.map(|word| (word, [(word, 1_000)].into())).into(),
        pocket: [Word::Lean, Word::Fair, Word::Rich]
            .map(|word| (word, [(word, 1_000)].into()))
            .into(),
    };
    Ok(BodyGeology::new(
        CanonicalId::new("ceres")?,
        470,
        GeologyTable::from_wire(&wire)?,
    )?)
}

fn mac(n: u8) -> Result<GeologyMac, mush_core::GeologySecretError> {
    let mut key = *b"rustmush-lode-geology-test-key-0";
    key[31] = n;
    Ok(GeologySecret::new(1, key)?.mac())
}

/// Every pocket size of three families, over some keys and pockets.
fn each(mut run: impl FnMut(&Lode, &Hole<'_>) -> R) -> R {
    let (lode, body) = (shipped()?, body()?);
    for n in 1..=6 {
        let mac = mac(n)?;
        for tonnes in 3..=24_u8 {
            for x in 0..12 {
                for family in OreFamily::ALL {
                    run(
                        &lode,
                        &Hole {
                            mac: &mac,
                            body: &body,
                            pocket: (x, i64::from(tonnes)),
                            family,
                            tonnes,
                        },
                    )?;
                }
            }
        }
    }
    Ok(())
}

/// The cores of a pocket add up to its tonnes, each lifts 1 t to the room and keeps at least a
/// tonne of plain ore, and what goes into the hopper weighs what leaves the ground.
#[test]
fn the_cores_of_a_pocket_are_its_tonnes_and_weigh_the_same() -> R {
    let goods = goods_table()?;
    each(|lode, hole| {
        let ore = CanonicalId::new(crate::surface::opening::ore_good(hole.family))?;
        let cores = lode.cores(hole);
        let group = lode.echo(hole, 0).ok_or("an echo")?.group;
        let mut depth = 0;
        for core in &cores {
            check_eq!(core.from_t, depth);
            check!((1..=lode.room_t()).contains(&core.tonnes));
            depth += core.tonnes;
            let sorted = lode.sorted(core, group, &ore, &goods).ok_or("weighed")?;
            check!(
                sorted.plain_t >= 1 && sorted.goods.get(&ore) == Some(&u64::from(sorted.plain_t))
            );
            check_eq!(sorted.debit_kg, sorted.credit_kg);
            check_eq!(sorted.debit_kg, u64::from(core.tonnes) * 1_000);
            check!(sorted.goods.values().all(|qty| *qty > 0));
        }
        check_eq!(depth, u32::from(hole.tonnes));
        check!(cores.last().is_some_and(|core| core.sign.is_none()));
        check_eq!(lode.cores(hole), cores, "the same ground tells the same");
        check_eq!(lode.core_at(hole, depth), None, "worked out");
        for core in &cores {
            check_eq!(lode.core_at(hole, core.from_t).as_ref(), Some(core));
        }
        // A plan may have stopped at any tonne: a core begins there too, and says no lie.
        for from_t in 0..depth {
            let core = lode.core_at(hole, from_t).ok_or("a core at every depth")?;
            check!(core.from_t == from_t && core.tonnes >= 1 && from_t + core.tonnes <= depth);
            check_eq!(core.sign.is_none(), from_t + core.tonnes == depth);
        }
        Ok(())
    })
}

/// No sign lies, and no crushed core, find or slab breaks a rule of the table.
#[test]
fn the_drill_never_lies() -> R {
    let (mut told, mut rings, mut finds, mut slabs, mut nests) = (0, 0, 0, 0, 0);
    each(|lode, hole| {
        let cores = lode.cores(hole);
        for (core, next) in cores.iter().zip(cores.iter().skip(1)) {
            let sign = core.sign.ok_or("a sign above a core")?;
            match sign {
                Sign::Richer => check!(next.grade > core.grade),
                Sign::Same => check!(next.grade == core.grade),
                Sign::Leaner => check!(next.grade < core.grade),
                Sign::Ring => rings += 1,
                Sign::None => {}
            }
            told += usize::from(!matches!(sign, Sign::None));
        }
        let odd = lode
            .echo(hole, 0)
            .is_some_and(|echo| echo.strength == Strength::Odd);
        let below: Vec<bool> = cores.iter().map(|core| core.odd_below).collect();
        check!(odd || !below.contains(&true));
        // "Still below you" is true above the core that brings it up, and false from there on.
        check!(below.is_sorted_by(|a, b| a >= b));
        for core in &cores {
            let find = lode.find_of(core);
            finds += usize::from(find.is_some());
            slabs += usize::from(core.odd == Some(Odd::Slab));
            nests += usize::from(core.odd == Some(Odd::Nest));
            check!(find.is_none() || (core.tonnes >= 2 && !core.crushed && core.odd.is_none()));
            check!(core.odd != Some(Odd::Slab) || (core.grade == Grade::Dull && !core.crushed));
            check!(
                !core.crushed || lode.heat(core.from_t).1 > 0,
                "a cool drill crushes nothing"
            );
        }
        if odd {
            let origins = cores
                .iter()
                .filter(|core| core.odd.is_some() || core.find.is_some())
                .count();
            check_eq!(origins, 1, "one thing made the echo");
        }
        Ok(())
    })?;
    check!(told > 0 && rings > 0 && finds > 0 && slabs > 0 && nests > 0);
    Ok(())
}

/// Rich ground has the best mineral of its group as often as the table says, and one more case of the
/// mineral below it where it has not. A crushed core names only what was there.
#[test]
fn the_best_mineral_is_as_rare_as_the_table_says() -> R {
    let mut table: Value = serde_json::from_str(LODE_JSON)?;
    table["best_case_pm"] = json!({ "metallic": 1_000, "heavy": 1_000, "briny": 0, "dark": 0 });
    let goods = goods_table()?;
    let lode = Lode::load(&trial(Some(table.to_string())), &goods, ROOM_T)?;
    let (mut with, mut without) = (0, 0);
    each(|_, hole| {
        let group = lode.echo(hole, 0).ok_or("an echo")?.group;
        let has = matches!(group, Group::Metallic | Group::Heavy);
        let [.., fourth, best] = lode.minerals(group);
        for mut core in lode.cores(hole) {
            if core.grade != Grade::Rich || core.tonnes < 2 {
                continue;
            }
            core.crushed = false;
            let cases: BTreeMap<_, _> = lode.cases(&core, group).into_iter().collect();
            check_eq!(cases.get(best), has.then_some(&1));
            // Without its best case a core has one more of the mineral below it.
            let mut twin = core.clone();
            twin.best = !core.best;
            let twin: BTreeMap<_, _> = lode.cases(&twin, group).into_iter().collect();
            let more = |cases: &BTreeMap<_, _>| cases.get(fourth).copied().unwrap_or(0);
            check_eq!(more(&twin).abs_diff(more(&cases)), 1);
            check_eq!(more(&twin) > more(&cases), has);
            let lost = lode.crushed_text(&core, group, &|good| good.to_string());
            check_eq!(lost.contains(best.as_str()), has);
            *if has { &mut with } else { &mut without } += 1;
        }
        Ok(())
    })?;
    check!(with > 0 && without > 0);
    Ok(())
}

/// **A grade has several mixes that are worth about the same**, so the same line of minerals comes up
/// at most about six times in 50 first cores, and no mix looks like one of another grade.
#[test]
fn first_cores_seldom_repeat() -> R {
    let goods = goods_table()?;
    let lode = shipped()?;
    let price = |good: &CanonicalId| goods.good(good).map_or(0, |good| good.reference_major);
    for group in [Group::Metallic, Group::Heavy, Group::Briny, Group::Dark] {
        let mut dearest = 0;
        for grade in Grade::ALL {
            let worths: Vec<u64> = lode
                .of_grade(grade)
                .iter()
                .map(|mix| {
                    let row = lode.minerals(group).iter().zip(mix);
                    row.map(|(good, n)| price(good) * u64::from(*n)).sum()
                })
                .collect();
            let count = u64::try_from(worths.len())?;
            let mean = worths.iter().sum::<u64>() / count;
            check!(count >= 4, "{grade:?} has {count} mixes");
            for worth in &worths {
                check!(
                    worth.abs_diff(mean) <= 16.max(mean / 10),
                    "{group:?} {grade:?} {worths:?}"
                );
                check!(*worth > dearest, "{group:?} {grade:?} {worths:?}");
            }
            dearest = worths.into_iter().max().unwrap_or(0);
        }
    }
    let (mut lines, mut tops) = (Vec::new(), Vec::new());
    each(|lode, hole| {
        let group = lode.echo(hole, 0).ok_or("an echo")?.group;
        let core = lode.core_at(hole, 0).ok_or("a core")?;
        if hole.family == OreFamily::StrategicElements {
            return Ok(());
        }
        lines.push(format!("{:?}", lode.cases(&core, group)));
        Ok(())
    })?;
    for evening in lines.as_chunks::<50>().0 {
        let mut seen: BTreeMap<&String, usize> = BTreeMap::new();
        for line in evening {
            *seen.entry(line).or_default() += 1;
        }
        tops.push(seen.into_values().max().unwrap_or(0));
    }
    let mean = tops.iter().sum::<usize>() * 10 / tops.len();
    check!(tops.len() > 50 && mean <= 60, "{mean} in ten: {tops:?}");
    Ok(())
}

/// A pilot hears every story of a find before one of them comes again, whatever the ground draws and
/// from whichever of their rigs.
#[test]
fn no_story_comes_again_before_the_others() -> R {
    let lode = shipped()?;
    for find in &lode.table.finds {
        let count = find.stories.len();
        check!(count >= 8, "{}", find.id);
        let mut told: Vec<u8> = Vec::new();
        for n in 0..200_u64 {
            // The worst ground: it draws the same number again and again.
            let story = find.story(if n < 100 { 3 } else { n * n }, &told);
            check!(usize::from(story) < count);
            let recent = told.iter().rev().take(count - 1);
            check!(recent.copied().all(|before| before != story), "{told:?}");
            told.push(story);
        }
    }
    Ok(())
}

/// The fullest notes fit the room that a rig's projection has for them.
#[test]
fn the_notes_of_a_rig_are_bounded() -> R {
    let lode = shipped()?;
    let heard = Heard {
        pocket: [127, 127],
        family: OreFamily::StrategicElements,
        from_t: 24,
        depth_t: 24,
    };
    let told = vec![(i64::MIN, 31_u8); MAX_STORIES];
    let finds = lode.table.finds.iter();
    let notes = CoreNotes {
        heard: vec![heard; MAX_HEARD],
        left: vec![(127, 127, OreFamily::StrategicElements, 24); MAX_LEFT],
        finds: finds.map(|find| (find.id.clone(), told.clone())).collect(),
    };
    let bytes = serde_json::to_vec(&notes)?.len();
    check!(
        bytes + 32 <= crate::surface::excursion::MAX_CORE_NOTES_BYTES,
        "{bytes}"
    );
    Ok(())
}

/// A hole is noted once, at its last depth, and a hole with an odd echo is the last one to go.
#[test]
fn the_notes_keep_the_holes_with_an_odd_echo() -> R {
    let mut notes = CoreNotes::default();
    let odd = |hole: &Left| hole.0 < 2;
    notes.leave((0, 0, OreFamily::Metals, 2), odd);
    notes.leave((0, 0, OreFamily::Metals, 5), odd);
    for x in 1..=200 {
        notes.leave((x, 0, OreFamily::Metals, 3), odd);
    }
    check_eq!(notes.left.len(), MAX_LEFT);
    check_eq!(notes.left[0], (0, 0, OreFamily::Metals, 5));
    check_eq!(notes.left[1].0, 1);
    check_eq!(notes.left[2].0, 200 - 61);
    Ok(())
}

/// **An odd echo is odd while its cause is down there.** Once the core with it is up, the hole reads
/// as its family and depth, like any other one. The words go by the public depth alone.
#[test]
fn an_odd_echo_is_plain_when_its_cause_is_up() -> R {
    let mut odd = 0;
    each(|lode, hole| {
        let fresh = lode.echo(hole, 0).ok_or("an echo")?;
        for core in lode.cores(hole) {
            let end = core.from_t + core.tonnes;
            let after = lode.echo(hole, end).ok_or("an echo")?;
            check_eq!((after.group, after.depth), (fresh.group, fresh.depth));
            check!(after.text().ends_with(&format!(", drilled to {end} t")));
            check_eq!(after.strength == Strength::Odd, core.odd_below);
            if fresh.strength == Strength::Odd && !core.odd_below {
                check!(
                    after.text().contains(after.group.word()),
                    "{}",
                    after.text()
                );
                odd += 1;
            }
            if fresh.strength != Strength::Odd {
                check_eq!(after.strength, fresh.strength);
            }
        }
        Ok(())
    })?;
    check!(odd > 0);
    Ok(())
}

/// The echo tells the group, how loud and how deep, and of the tonnes nothing but the depth word.
#[test]
fn an_echo_tells_no_class() -> R {
    let lode = shipped()?;
    let (body, mac) = (body()?, mac(1)?);
    let hole = |x, tonnes| Hole {
        mac: &mac,
        body: &body,
        pocket: (x, 0),
        family: OreFamily::Metals,
        tonnes,
    };
    let mut texts = BTreeSet::new();
    for x in 0..400 {
        // A lean pocket and a fair one can both hold 6 t; 12 t is fair or rich.
        for (a, b) in [(3, 6), (7, 11), (12, 24)] {
            check_eq!(lode.echo(&hole(x, a), 0), lode.echo(&hole(x, b), 0));
        }
        let echo = lode.echo(&hole(x, 7), 0).ok_or("an echo")?;
        texts.insert(echo.text());
    }
    check_eq!(lode.echo(&hole(0, 0), 0), None);
    let wanted = [
        "faint heavy echo",
        "faint metallic echo",
        "odd echo, no match",
        "strong heavy echo",
        "strong metallic echo",
    ];
    check_eq!(texts.into_iter().collect::<Vec<_>>(), wanted);
    Ok(())
}

/// The draws of one key, pinned: a change of the message or of an order of the draws moves the
/// ground of every hole that a player has opened.
#[test]
fn the_ground_of_a_test_key_is_pinned() -> R {
    let lode = shipped()?;
    let (body, mac) = (body()?, mac(1)?);
    let mut text = Vec::new();
    for (x, family, tonnes) in [
        (0, OreFamily::Metals, 13),
        (1, OreFamily::Volatiles, 7),
        (2, OreFamily::CarbonFeedstock, 20),
        (3, OreFamily::StrategicElements, 4),
    ] {
        let hole = Hole {
            mac: &mac,
            body: &body,
            pocket: (x, 5),
            family,
            tonnes,
        };
        text.push(lode.echo(&hole, 0).ok_or("an echo")?.text());
        text.extend(lode.cores(&hole).iter().map(|core| {
            format!(
                "{}+{} {}{}{}{} {}",
                core.from_t,
                core.tonnes,
                core.grade.word(),
                if core.grade == Grade::Rich && core.best {
                    " best"
                } else {
                    ""
                },
                if core.crushed { " crushed" } else { "" },
                lode.find_of(core)
                    .map_or_else(String::new, |find| format!(" {}", find.id)),
                core.sign.map_or("-", Sign::word)
            )
        }));
    }
    check_eq!(
        text,
        [
            "strong metallic echo, deep",
            "0+3 fair richer",
            "3+3 good crushed none",
            "6+3 fair crushed same",
            "9+2 fair crushed richer",
            "11+2 good crushed -",
            "faint briny echo",
            "0+3 fair richer",
            "3+2 rich best crushed leaner",
            "5+2 dull -",
            "strong dark echo, deep",
            "0+2 dull none",
            "2+3 fair crushed leaner",
            "5+2 dull sealed_crate richer",
            "7+2 fair crushed same",
            "9+3 fair crushed same",
            "12+2 fair crushed same",
            "14+3 fair crushed leaner",
            "17+2 dull crushed none",
            "19+1 dull -",
            "strong heavy echo, shallow",
            "0+2 dull none",
            "2+2 fair crushed -"
        ]
    );
    Ok(())
}

/// A table with anything wrong is refused whole, with the reason.
#[test]
fn a_wrong_table_is_refused_whole() -> R {
    let goods = goods_table()?;
    let refused = |edit: &dyn Fn(&mut Value)| -> R<String> {
        let mut table: Value = serde_json::from_str(LODE_JSON)?;
        edit(&mut table);
        match Lode::load(&trial(Some(table.to_string())), &goods, ROOM_T) {
            Ok(_) => Err("the table is taken".into()),
            Err(reason) => Ok(reason),
        }
    };
    let case = |edit: &dyn Fn(&mut Value), words: &str| -> R {
        let reason = refused(edit)?;
        check!(reason.contains(words), "{reason:?} does not say {words:?}");
        Ok(())
    };
    case(&|t| t["version"] = json!(2), "version 2")?;
    case(&|t| t["site"] = json!("juling_port"), "not ahuna_port")?;
    case(&|t| t["new"] = json!(1), "unknown field")?;
    case(&|t| t["odd"]["slab_pm"] = json!(1), "adds up to")?;
    case(&|t| t["finds"][0]["share_pm"] = json!(1), "adds up to")?;
    case(
        &|t| t["quality_pm"]["faint"]["lode"] = json!(1),
        "adds up to",
    )?;
    case(&|t| t["grade_pm"]["lode"][0] = json!(1), "adds up to")?;
    case(&|t| t["echo"]["odd_pm"] = json!(1_001), "at most 1000")?;
    case(
        &|t| t["best_case_pm"]["heavy"] = json!(1_001),
        "at most 1000",
    )?;
    case(&|t| t["heat"][1]["crush_pm"] = json!(475), "whole number")?;
    case(&|t| t["core"]["tonnes"] = json!([2, 4]), "up to its room")?;
    case(&|t| t["core"]["secs"] = json!(0), "IC seconds")?;
    case(
        &|t| {
            t["core"]["tonnes"] = json!([2, 4]);
            t["core"]["room_t"] = json!(4);
        },
        "more than the 3 t",
    )?;
    case(&|t| t["cases_by_rank"]["dull"][1][0] = json!(6), "10 cases")?;
    case(&|t| t["cases_by_rank"]["dull"] = json!([]), "10 cases")?;
    case(
        &|t| t["one_grade_better_pm"]["deep"] = json!(1),
        "not a depth",
    )?;
    case(
        &|t| t["groups"]["dark"][0] = json!("no_such_good"),
        "goods table",
    )?;
    case(
        &|t| t["groups"]["dark"][0] = json!("metal_ore"),
        "are not a tonne",
    )?;
    case(
        &|t| t["groups"]["dark"][0] = json!("decoy_canister"),
        "stow as ore",
    )?;
    case(
        &|t| t["groups"]["metallic"][0] = json!("boot_clay_ore"),
        "packs looser",
    )?;
    case(
        &|t| t["groups"]["dark"][0] = json!("sky_silver_ore"),
        "marked wrongly",
    )?;
    case(
        &|t| t["texts"]["richer"] = json!("Richer below."),
        "lacks its",
    )?;
    case(&|t| t["finds"][0]["stories"] = json!([]), "1 to 32 stories")?;
    case(
        &|t| t["finds"][0]["stories"] = json!(vec![["x"]; 33]),
        "1 to 32",
    )?;
    Ok(())
}

/// The words of a question: the number is the heat's, by the depth alone.
#[test]
fn the_question_tells_the_odds() -> R {
    let lode = shipped()?;
    check_eq!(
        lode.question(Sign::Richer, false, 2),
        "Richer below, if the core holds: 53 in 100 come up crushed."
    );
    check_eq!(
        lode.question(Sign::None, true, 8),
        "No clear sign from below. 92 in 100 full cores come up crushed here. Whatever made that \
         echo is still below you."
    );
    check_eq!(
        [0, 5].map(|depth| lode.heat_text(depth)),
        [
            "The drill is cool.",
            "The drill is hot: 82 in 100 full cores come up crushed."
        ]
    );
    check_eq!(
        [0, 1, 2, 4, 5, 7, 8, 24].map(|depth| lode.heat(depth)),
        [
            ("cool", 0),
            ("cool", 0),
            ("warm", 53),
            ("warm", 53),
            ("hot", 82),
            ("hot", 82),
            ("very hot", 92),
            ("very hot", 92),
        ]
    );
    Ok(())
}
