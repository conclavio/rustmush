//! **The key table of the terminal** (doc 53 unit CL.11): every key that the TUI takes stands in the help. This
//! reads the code that takes the keys, and `docs/help/tui.md`, `cockpit.md` and `space.md`, which print them.

#![cfg(test)]

use std::collections::BTreeSet;
use std::path::Path;

use super::screen::builtin_screens;

type Keys = BTreeSet<String>;

fn read(path: &str) -> String {
    let file = Path::new(env!("CARGO_MANIFEST_DIR")).join(path);
    std::fs::read_to_string(file).unwrap_or_else(|error| panic!("{path}: {error}"))
}

/// The keys that a piece of code names: `Key::Char('x' | 'X')`, `Key::F(10)`, `Key::PgUp`. A letter that the
/// same arm takes in both cases is one key.
fn taken(source: &str) -> Keys {
    let mut keys = Keys::new();
    for part in source.split("Key::").skip(1) {
        let end = part.find(|c: char| !c.is_alphanumeric()).unwrap_or(0);
        let (name, rest) = part.split_at(end);
        let inside = rest.strip_prefix('(').and_then(|rest| {
            // `Key::Char(')')` has none of its own.
            rest.split_once(')').map(|(inside, _)| inside)
        });
        match (name, inside) {
            ("Char" | "Ctrl" | "Alt", Some(inside)) => {
                let letters: Vec<char> = letters(inside);
                for c in &letters {
                    let pair = c.is_ascii_uppercase() && letters.contains(&c.to_ascii_lowercase());
                    let key = if *c == ' ' {
                        "Space".to_owned()
                    } else {
                        c.to_string()
                    };
                    match name {
                        _ if pair => {}
                        "Char" => _ = keys.insert(key),
                        _ => _ = keys.insert(format!("{name}-{}", key.to_ascii_uppercase())),
                    }
                }
            }
            ("F", Some(inside)) => {
                let numbers = inside.split(|c: char| !c.is_ascii_digit());
                keys.extend(numbers.filter(|n| !n.is_empty()).map(|n| format!("F{n}")));
            }
            ("BackTab", _) => _ = keys.insert("Shift-Tab".to_owned()),
            (
                "Enter" | "Esc" | "Tab" | "Backspace" | "Delete" | "Up" | "Down" | "Left" | "Right"
                | "PgUp" | "PgDn" | "Home" | "End",
                _,
            ) => _ = keys.insert(name.to_owned()),
            _ => {}
        }
    }
    keys
}

/// The character literals of a pattern.
fn letters(pattern: &str) -> Vec<char> {
    let mut found = Vec::new();
    let mut rest = pattern;
    while let Some((_, after)) = rest.split_once('\'') {
        let after = after.strip_prefix('\\').unwrap_or(after);
        let mut chars = after.chars();
        found.extend(chars.next());
        rest = chars.as_str().strip_prefix('\'').unwrap_or_default();
    }
    found
}

/// The keys in the first column of the rows of `text`.
fn shown(text: &str, indent: &str) -> Keys {
    let mut keys = Keys::new();
    for line in text.lines() {
        let Some(row) = line
            .strip_prefix(indent)
            .filter(|row| !row.starts_with(' '))
        else {
            continue;
        };
        // A table that is not indented stands among prose.
        let column = match row.split_once("  ") {
            Some((column, _)) => column,
            None if indent.is_empty() => continue,
            None => row,
        };
        for word in column.split(' ') {
            let bare = word.trim_matches(['(', ')']);
            let word = if bare.chars().count() > 1 {
                bare.trim_end_matches(',')
            } else {
                bare
            };
            match word {
                "arrows" => keys.extend(["Up", "Down", "Left", "Right"].map(str::to_owned)),
                "space" => _ = keys.insert("Space".to_owned()),
                "Shift+Tab" => _ = keys.insert("Shift-Tab".to_owned()),
                _ => match word.split_once(['–', '-']) {
                    Some((from, to))
                        if !from.is_empty() && to.ends_with(|c: char| c.is_ascii_digit()) =>
                    {
                        let digit =
                            |of: &str| of.trim_start_matches('F').parse::<u8>().unwrap_or(0);
                        let f = if from.starts_with('F') { "F" } else { "" };
                        keys.extend((digit(from)..=digit(to)).map(|n| format!("{f}{n}")));
                    }
                    _ => {
                        keys.insert(word.to_owned());
                        keys.extend(
                            word.split('/')
                                .filter(|part| !part.is_empty())
                                .map(str::to_owned),
                        );
                    }
                },
            }
        }
    }
    keys
}

/// The part of a page below a heading, down to the next one of its level.
fn below<'a>(page: &'a str, heading: &str) -> &'a str {
    let level = heading.split(' ').next().unwrap();
    let at = page
        .find(&format!("{heading}\n"))
        .unwrap_or_else(|| panic!("no {heading}"));
    let body = &page[at + heading.len()..];
    let next = |mark: &str| body.find(&format!("\n{mark} ")).unwrap_or(body.len());
    let ends = (2..=level.len())
        .map(|n| next(&"#".repeat(n)))
        .min()
        .unwrap();
    &body[..ends]
}

/// The code of a file, without its tests.
fn code(file: &str) -> String {
    let source = read(&format!("src/tui/{file}")).replace("\r\n", "\n");
    let end = ["mod ", "pub(super) mod "]
        .iter()
        .filter_map(|module| source.find(&format!("\n#[cfg(test)]\n{module}")))
        .min()
        .unwrap_or(source.len());
    source[..end].to_owned()
}

/// The part of `source` from one mark up to the next.
fn between<'a>(source: &'a str, from: &str, to: &str) -> &'a str {
    let at = source.find(from).unwrap_or_else(|| panic!("no `{from}`"));
    let end = source[at..]
        .find(to)
        .unwrap_or_else(|| panic!("no `{to}` after `{from}`"));
    &source[at..at + end]
}

#[test]
fn every_key_that_the_tui_takes_is_in_its_help() {
    let tui = read("../../docs/help/tui.md").replace("\r\n", "\n");
    let cockpit = read("../../docs/help/cockpit.md").replace("\r\n", "\n");
    let space = read("../../docs/help/space.md").replace("\r\n", "\n");
    let help = |headings: &[&str]| -> Keys {
        headings
            .iter()
            .flat_map(|h| shown(below(&tui, h), "  "))
            .collect()
    };
    let mut missing = Vec::new();
    let mut check = |of: &str, source: &str, help: &Keys, open: &[&str]| {
        for key in taken(source) {
            // The key of a letter with Shift that is not told apart, or one that another table has.
            if !help.contains(&key) && !open.contains(&key.as_str()) {
                missing.push(format!("{of}: {key}"));
            }
        }
    };

    let walk = code("port_walk.rs");
    let drawer = between(
        &walk,
        "Letting go of a key, or holding it, is no press",
        "fn trade_row_count",
    );
    let all = "### The port drawer";
    let tabs = [
        (
            "Trade",
            "PortDrawerKind::Jobs => match key",
            "### The port drawer: Trade",
        ),
        (
            "Jobs",
            "PortDrawerKind::Industry => match key",
            "### The port drawer: Jobs and Works",
        ),
        (
            "Industry",
            "PortDrawerKind::Sailing => match key",
            "### The port drawer: Jobs and Works",
        ),
        (
            "Sailing",
            "PortDrawerKind::Coop => match key",
            "### The port drawer: Sailing",
        ),
        (
            "Coop",
            "PortDrawerKind::Sim => match key",
            "### The port drawer: Co-op",
        ),
        (
            "Sim",
            "PortDrawerKind::Npc => match key",
            "### The port drawer: Sim",
        ),
    ];
    for (tab, next, heading) in tabs {
        let from = format!("PortDrawerKind::{tab} => ");
        let from = if tab == "Trade" {
            format!("{from}{{")
        } else {
            format!("{from}match key")
        };
        check(
            tab,
            between(drawer, &from, next),
            &help(&[all, heading]),
            &[],
        );
    }
    let (common, person) = (
        &drawer[..drawer.find("PortDrawerKind::Trade => {").unwrap()],
        &drawer[drawer.find("PortDrawerKind::Npc => match key").unwrap()..],
    );
    // The box of the ship's name takes its letters as they are, and the rest names keys that a tab has.
    check(
        "drawer",
        common,
        &help(&[
            all,
            "### The port drawer: Trade",
            "### The port drawer: Sailing",
            "### The port drawer: Co-op",
        ]),
        &["-", "'", "Space"],
    );
    check(
        "person",
        person,
        &help(&[all, "### The port drawer: a person"]),
        &[],
    );
    check(
        "matches",
        &code("port_walk/matches.rs"),
        &help(&[all, "### The port drawer: Sim"]),
        &[],
    );
    // It passes on what the whole TUI takes.
    let anywhere = ["## Keys"];
    let on_foot = between(
        &walk,
        "Pass global screen digits",
        "fn resolved_feed_quest_target",
    );
    check(
        "on foot",
        on_foot,
        &help(&["### The station picture", "## Keys"]),
        &["F7"],
    );

    check(
        "quests",
        between(
            &code("quests.rs"),
            "fn handle_key_full",
            "fn next_step_line",
        ),
        &help(&["### Your quests"]),
        &[],
    );
    check("desks", &code("desk.rs"), &help(&["### The desks"]), &[]);
    check(
        "look",
        &code("avatar_modal.rs"),
        &help(&["### Your avatar's look"]),
        &[],
    );
    check(
        "workshop",
        &code("mind_workshop.rs"),
        &help(&["### The mind workshop"]),
        &[],
    );
    check(
        "market",
        &code("market.rs"),
        &help(&["### The mind market"]),
        &[],
    );
    check("app", &code("app.rs"), &help(&anywhere), &[]);
    check(
        "questions",
        &code("app/questions.rs"),
        &help(&["### The questions of the game"]),
        &[],
    );

    // The pictures of a fight and of a ship.
    let own = space
        .lines()
        .find(|line| line.starts_with("A client can have keys"))
        .expect("the keys of its own");
    let (bridge, docking) = below(&space, "### The keys of the bridge")
        .split_once("In the docking view")
        .expect("the two tables");
    let mut bridge = shown(bridge, "");
    let mut docking = shown(docking, "");
    for keys in [&mut bridge, &mut docking] {
        keys.extend(own.split('`').skip(1).step_by(2).map(str::to_owned));
    }
    let pictures = code("pixel.rs");
    let parts = [
        (
            "replay",
            "The replay's own keys (G.8",
            "The doll's (G.6a)",
            Keys::new(),
        ),
        (
            "bridge",
            "The keys of the bridge, the same on all",
            "Station & Ship Walk (",
            bridge,
        ),
        (
            "walk",
            "Station & Ship Walk (",
            "6-DOF Docking Camera's keys",
            Keys::new(),
        ),
        (
            "docking",
            "6-DOF Docking Camera's keys",
            "A held letter's repeats",
            docking,
        ),
        (
            "cockpit",
            "A held letter's repeats",
            "\n    }\n",
            shown(below(&cockpit, "## The picture"), "  "),
        ),
    ];
    for (picture, from, to, mut keys) in parts {
        // Each passes on what the whole TUI takes.
        keys.extend(help(&["## Keys"]));
        match picture {
            "replay" => keys.extend(help(&["### The picture of a replay"])),
            "walk" => keys.extend(help(&["### The station picture"])),
            _ => {}
        }
        // The page of the ship writes a letter as it stands on the key.
        if matches!(picture, "bridge" | "docking") {
            let lower: Vec<String> = keys.iter().map(|key| key.to_ascii_lowercase()).collect();
            keys.extend(lower);
        }
        // `r` is a switch for the staff's load test, and the docking view leaves `p` to the screen below it.
        let open: &[&str] = match picture {
            "cockpit" => &["r"],
            "docking" => &["p"],
            _ => &[],
        };
        check(picture, between(&pictures, from, to), &keys, open);
    }

    // The letters of the screens.
    let letters = below(&tui, "### The letters of the screens");
    for screen in builtin_screens() {
        let rows = [
            (screen.name, Some(&screen.keys)),
            ("replay", screen.alt_keys.as_ref()),
        ];
        for (name, bindings) in rows {
            let row = letters
                .lines()
                .filter_map(|line| line.strip_prefix("  ")?.split_once("  "))
                .find(|(names, _)| names.split(", ").any(|word| word == name))
                .map_or("", |(_, row)| row);
            for binding in bindings.into_iter().flatten() {
                let key = binding.key.to_string();
                if !row.split_whitespace().any(|word| word == key) {
                    missing.push(format!("{name}: {key}"));
                }
            }
        }
    }
    assert!(missing.is_empty(), "not in docs/help: {missing:#?}");
}
