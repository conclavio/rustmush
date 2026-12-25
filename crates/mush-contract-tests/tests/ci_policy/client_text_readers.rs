//! **The clients' readers of printed text** (doc 53 unit CL.20a, ruling Q-53-2).
//!
//! The three clients work out a player's business from the sentences that the server prints, and
//! doc 53c moves them onto feeds one desk at a time. `client-text-readers.toml` lists what still
//! reads text, each with its file and the unit that deletes it. This gate holds the list to the
//! source both ways: a reader that is not on the list fails, and so does a row that no code
//! matches. So the list only gets shorter.
//!
//! ## What is found in the source
//!
//! - **A function that reads lines**: a function or method that is not private, is named `parse…`,
//!   `tryParse…`, `fold…`, `observe…` or `ingest…`, and takes text. Its parameter is named for a
//!   line (`line`, `rawLines`), or its own name ends in `line`, `lines`, `output` or `sys`.
//!   Private helpers are not found: something on the list calls them.
//! - **A hidden command**: an entry of the lists that keep a reply out of the log.
//! - **The tests of a shared listener.** Several units each delete a part of `observeSys` and of its
//!   Unity twins. A row for one part gives in `tests` how many text tests it has there, and
//!   together the rows must give what the function has. The count does not follow names, so renaming
//!   a pattern changes nothing.
//!
//! A row can also name a function that these rules do not find. Then the gate only checks that it is
//! still there.
//!
//! ## When a desk moves
//!
//! Its unit deletes the readers and their rows, and adds its own name to `landed`. From then on no
//! row may name it.

use std::collections::{BTreeMap, BTreeSet};
use std::fs;

use mush_contract_tests::scan;
use serde::Deserialize;

/// The list, beside this crate's `Cargo.toml`.
const LIST: &str = "client-text-readers.toml";

/// Where each client's sources are, and their extensions. The studio edits packs and reads no line
/// of the game.
const SOURCES: [(&str, &[&str]); 3] = [
    ("web/src", &["ts", "svelte"]),
    ("unity/Assets/_TacSim/Scripts/Runtime", &["cs"]),
    ("crates/mush-net-ssh/src/tui", &["rs"]),
];

/// The lists of hidden commands: the file, where a list starts and where it ends. An array starts at
/// its name, so a change of its type or a missing one hides nothing from this gate.
const HIDDEN: [(&str, &str, &str); 5] = [
    (
        "web/src/lib/tacsim/chatOffers.ts",
        "const SILENT_EXACT_OR_PREFIX_VERBS",
        "])",
    ),
    (
        "web/src/lib/tacsim/chatOffers.ts",
        "const SILENT_BARE_ONLY_VERBS",
        "])",
    ),
    (
        "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUiCommandSanitizer.cs",
        "public static bool IsBackgroundUiQuery(",
        "default:",
    ),
    (
        "crates/mush-net-ssh/src/tui/chat_offers.rs",
        "const SILENT_EXACT_OR_PREFIX_VERBS",
        "];",
    ),
    (
        "crates/mush-net-ssh/src/tui/chat_offers.rs",
        "const SILENT_BARE_ONLY_VERBS",
        "];",
    ),
];

/// How a function of the web or of Unity tests a line: with a pattern, or against a sentence.
const TESTS: [&str; 15] = [
    ".exec(",
    ".test(",
    ".IsMatch(",
    ".Match(",
    ".Matches(",
    ".StartsWith(\"",
    ".EndsWith(\"",
    ".IndexOf(\"",
    ".Contains(\"",
    ".Equals(\"",
    ".match(",
    ".startsWith(\"",
    ".endsWith(\"",
    ".indexOf(\"",
    ".includes(\"",
];

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct List {
    /// The units whose desks have moved.
    landed: Vec<String>,
    /// File, then what is read there.
    readers: BTreeMap<String, BTreeMap<String, Row>>,
    /// File, then the unit that takes the commands off its lists.
    hidden: BTreeMap<String, BTreeMap<String, Vec<String>>>,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Row {
    functions: Vec<String>,
    /// How many text tests of its one function are this row's.
    tests: Option<usize>,
    /// The units that delete it, each a part of it when there are more.
    units: Vec<String>,
}

/// One function or method, as it is declared.
#[derive(Debug, PartialEq)]
struct Function<'a> {
    name: &'a str,
    private: bool,
    params: &'a str,
    /// From the declaration to the brace that closes it.
    body: &'a str,
}

fn identifier(c: char) -> bool {
    c.is_alphanumeric() || c == '_' || c == '#'
}

/// Every function that `source` declares. It goes by lines: all three languages are formatted, so a
/// declaration starts its line, and its closing brace stands under it.
fn functions<'a>(file: &str, source: &'a str) -> Vec<Function<'a>> {
    let mut found = Vec::new();
    let mut at = 0;
    for line in source.split_inclusive('\n') {
        let start = at;
        at += line.len();
        let text = line.trim_start();
        let indent = &line[..line.len() - text.len()];
        // The type parameters of a generic function can stand on lines of their own.
        let below = text.trim_end().ends_with('<');
        let end = below.then(|| source[start..].find(">(")).flatten();
        let text = end.map_or(text, |end| &source[start + indent.len()..start + end + 2]);
        let Some(mut paren) = text.find('(') else {
            continue;
        };
        if file.ends_with(".cs") && text[..paren].ends_with(' ') {
            // What it returns is a tuple, and its parameters stand in the next pair.
            let tuple = argument_list(&text[paren..]).map_or(0, |list| list.len() + 2);
            let Some(next) = text[paren + tuple..].find('(') else {
                continue;
            };
            paren += tuple + next;
        }
        let mut head = without_type_params(&text[..paren]);
        let web = file.ends_with(".ts") || file.ends_with(".svelte");
        let value = head.trim_end_matches("async ");
        let value = value.trim_end_matches("$derived.by");
        if web && let Some(assigned) = value.strip_suffix("= ") {
            // `const foldLines = (line: string) => …`, or `const plan = $derived.by(() => …`
            head = assigned.trim_end();
        }
        let name = head.rsplit(|c| !identifier(c)).next().unwrap_or_default();
        let before = &head[..head.len() - name.len()];
        let has = |word: &str| before.split_whitespace().any(|w| w == word);
        let (declares, private) = if file.ends_with(".rs") {
            (has("fn"), false)
        } else if file.ends_with(".cs") {
            let access = ["public", "internal", "protected", "private"];
            (
                access.into_iter().any(has) && !before.contains('='),
                has("private"),
            )
        } else if has("function") || has("const") {
            (true, !has("export") && file.ends_with(".ts"))
        } else {
            // A method of a class: two spaces in, and nothing before its name but a modifier.
            let modifiers = ["async", "private", "public", "static"];
            let method = indent == "  "
                && before.split_whitespace().all(|w| modifiers.contains(&w))
                && !["if", "for", "while", "switch", "catch", "return"].contains(&name);
            (method, has("private") || name.starts_with('#'))
        };
        let open = start + indent.len() + paren;
        let Some(params) = (declares && !name.is_empty())
            .then(|| argument_list(&source[open..]))
            .flatten()
        else {
            continue;
        };
        let after = open + params.len();
        let close = source[after..].find(&format!("\n{indent}}}"));
        found.push(Function {
            name,
            private,
            params,
            body: &source[start..close.map_or(source.len(), |rel| after + rel)],
        });
    }
    found
}

/// `fn parse_rows<T: Row>` without the angle brackets at its end.
fn without_type_params(head: &str) -> &str {
    let mut depth = 0_usize;
    for (at, c) in head.char_indices().rev() {
        match c {
            '>' => depth += 1,
            _ if depth == 0 => return head,
            '<' if depth == 1 => return &head[..at],
            '<' => depth -= 1,
            _ => {}
        }
    }
    head
}

/// The text between the parenthesis that `text` starts with and the one that closes it.
fn argument_list(text: &str) -> Option<&str> {
    let mut depth = 0_usize;
    for (at, c) in text.char_indices() {
        match c {
            '(' => depth += 1,
            ')' => {
                depth -= 1;
                if depth == 0 {
                    return Some(&text[1..at]);
                }
            }
            _ => {}
        }
    }
    None
}

/// The names of the parameters that hold text, one line or many.
fn text_params(params: &str) -> Vec<&str> {
    // A comma inside `Map<string, string>` cuts a type in two, and the rest names no text.
    params
        .split(',')
        .filter_map(|param| {
            let param = param.split('=').next().unwrap_or_default().trim();
            let (name, kind) = match param.split_once(':') {
                Some((name, kind)) => (name.trim_end_matches('?'), kind),
                // C#: the type stands before the name.
                None => param.rsplit_once(' ').map(|(kind, name)| (name, kind))?,
            };
            let kind = kind.trim().trim_start_matches("readonly ");
            let one = ["string", "string?", "&str", "String"].contains(&kind)
                || kind.starts_with("string |");
            let many = [
                "string[]",
                "ReadonlyArray<string>",
                "&[String]",
                "&[&str]",
                "IReadOnlyList<string>",
                "IEnumerable<string>",
                "List<string>",
            ];
            (one || many.contains(&kind)).then_some(name.trim())
        })
        .collect()
}

/// Whether the function reads lines of text, by the rule at the top of this file.
fn reads_lines(function: &Function<'_>) -> bool {
    let name = function.name.replace('_', "").to_lowercase();
    let verbs = ["parse", "tryparse", "fold", "observe", "ingest"];
    if function.private || !verbs.iter().any(|verb| name.starts_with(verb)) {
        return false;
    }
    let texts = text_params(function.params);
    let named_for_a_line = |param: &&str| {
        let param = param.to_lowercase();
        param.ends_with("line") || param.ends_with("lines")
    };
    let ends = ["line", "lines", "output", "sys"];
    texts.iter().any(named_for_a_line)
        || (!texts.is_empty() && ends.iter().any(|end| name.ends_with(end)))
}

/// How many times the function tests a text. Comments do not count.
fn count_tests(function: &Function<'_>) -> usize {
    function
        .body
        .lines()
        .filter(|line| !line.trim_start().starts_with("//"))
        .flat_map(|line| TESTS.iter().map(move |test| line.matches(test).count()))
        .sum()
}

/// The words of a list in the source, from `start` to `end`: of an array, a `switch` or a type.
fn quoted<'a>(source: &'a str, start: &str, end: &str) -> Vec<&'a str> {
    let Some((_, rest)) = source.split_once(start) else {
        return Vec::new();
    };
    // The entries of an array come after the first bracket of its value, not of its type.
    let rest = if start.starts_with("const ") {
        let value = rest.split_once('=').map_or("", |(_, value)| value);
        match value.split_once('[') {
            Some((open, entries)) if !open.contains(';') => entries,
            _ => return Vec::new(),
        }
    } else {
        rest
    };
    let list = rest.split_once(end).map_or(rest, |(list, _)| list);
    let entry = |line: &&str| {
        ["\"", "case \"", "| \""]
            .iter()
            .any(|open| line.starts_with(open))
    };
    list.lines()
        .map(str::trim_start)
        .filter(entry)
        .flat_map(|line| line.split('"').skip(1).step_by(2))
        .collect()
}

/// What of the list does not match `sources`, each a file by its path and its text.
fn problems(list: &List, sources: &BTreeMap<String, String>) -> Vec<String> {
    let mut problems = Vec::new();
    let none = BTreeMap::new();
    for (file, source) in sources {
        let functions = functions(file, source);
        let rows = list.readers.get(file).unwrap_or(&none);
        let listed: BTreeSet<&str> = rows
            .values()
            .flat_map(|row| row.functions.iter().map(String::as_str))
            .collect();
        for function in functions.iter().filter(|function| reads_lines(function)) {
            if !listed.contains(function.name) {
                problems.push(format!(
                    "{file}: `{}` reads the server's text and is not on the list. Read a feed \
                     (docs/interface/08-panel-feeds.md)",
                    function.name
                ));
            }
        }
        let mut claimed: BTreeMap<&str, usize> = BTreeMap::new();
        for (what, row) in rows {
            for name in &row.functions {
                if !functions.iter().any(|function| function.name == name) {
                    problems.push(format!("{file}: \"{what}\" names `{name}`, which is gone"));
                }
            }
            if let Some(tests) = row.tests {
                let name = row.functions.first().map_or("", String::as_str);
                *claimed.entry(name).or_default() += tests;
            }
        }
        for (name, claimed) in claimed {
            let own = functions.iter().filter(|function| function.name == name);
            let counted: usize = own.map(count_tests).sum();
            if counted != claimed {
                problems.push(format!(
                    "{file}: `{name}` tests a text {counted} times, and its rows give {claimed}. Count \
                     what changed in the row of what it reads, with the unit that deletes it"
                ));
            }
        }
    }
    let gone = |file: &&String| !sources.contains_key(*file);
    for file in list.readers.keys().chain(list.hidden.keys()).filter(gone) {
        problems.push(format!("{file}: there is no such file"));
    }

    for file in HIDDEN
        .iter()
        .map(|(file, ..)| *file)
        .collect::<BTreeSet<_>>()
    {
        let source = sources.get(file).map_or("", String::as_str);
        let hidden: BTreeSet<&str> = HIDDEN
            .iter()
            .filter(|(of, ..)| *of == file)
            .flat_map(|(_, start, end)| quoted(source, start, end))
            .collect();
        let mut listed = BTreeSet::new();
        for command in list
            .hidden
            .get(file)
            .into_iter()
            .flat_map(BTreeMap::values)
            .flatten()
        {
            if !listed.insert(command.as_str()) {
                problems.push(format!("{file}: `{command}` is listed twice"));
            }
        }
        for command in hidden.difference(&listed) {
            problems.push(format!(
                "{file}: `{command}` is hidden and is not on the list"
            ));
        }
        for command in listed.difference(&hidden) {
            problems.push(format!(
                "{file}: `{command}` is on the list and is not hidden"
            ));
        }
    }

    let of_readers = list.readers.values().flat_map(BTreeMap::iter);
    let of_hidden = list.hidden.values().flat_map(BTreeMap::keys);
    let units = of_readers
        .flat_map(|(what, row)| {
            // A row without a unit is a reader that nobody is going to delete.
            let units = row.units.iter().map(String::as_str);
            let missing = row.units.is_empty().then_some("");
            units.chain(missing).map(move |unit| (what.as_str(), unit))
        })
        .chain(of_hidden.map(|unit| ("a hidden command", unit.as_str())));
    for (what, unit) in units {
        if !unit.starts_with("CL.") {
            problems.push(format!("\"{what}\": \"{unit}\" is no unit that deletes it"));
        }
        if list.landed.iter().any(|landed| landed == unit) {
            problems.push(format!("\"{what}\": {unit} has landed and left it"));
        }
    }
    problems
}

/// Every source of the three clients, without its tests.
fn sources() -> BTreeMap<String, String> {
    let root = scan::repo_root();
    let mut sources = BTreeMap::new();
    for (dir, extensions) in SOURCES {
        let files = scan::files(
            &root.join(dir),
            extensions,
            &["designer", "content", "fixtures"],
        );
        assert!(!files.is_empty(), "{dir} has no sources");
        for path in files {
            let file = scan::relative(&root, &path);
            if file.ends_with(".test.ts") {
                continue;
            }
            let text = fs::read_to_string(&path).unwrap_or_else(|err| panic!("{file}: {err}"));
            let text = text.replace("\r\n", "\n");
            let rust = file.ends_with(".rs");
            sources.insert(file, if rust { without_tests(text) } else { text });
        }
    }
    sources
}

/// The Rust source without its test-only items, wherever they stand. The strings stay: the hidden
/// commands are read from them.
fn without_tests(mut text: String) -> String {
    let items = scan::cfg_test_items(&scan::strip_comments_and_literals(&text));
    for item in items.into_iter().rev() {
        text.replace_range(item, "");
    }
    text
}

fn read_list() -> List {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join(LIST);
    let text = fs::read_to_string(&path).unwrap_or_else(|err| panic!("{LIST}: {err}"));
    toml::from_str(&text).unwrap_or_else(|err| panic!("{LIST}: {err}"))
}

#[test]
fn every_reader_is_on_the_list_and_every_row_is_in_the_source() {
    let problems = problems(&read_list(), &sources());
    assert!(
        problems.is_empty(),
        "{} of {LIST} and the clients do not agree:\n{}",
        problems.len(),
        problems.join("\n")
    );
}

/// A small client of each kind, and the list of its readers.
fn sample() -> (List, BTreeMap<String, String>) {
    let list = r##"
        landed = ["CL.31"]
        [readers."web/src/lib/stores/tacsim.svelte.ts"]
        "the voyage" = { functions = ["observeSys"], tests = 2, units = ["CL.32"] }
        "the seat" = { functions = ["observeSys"], tests = 1, units = ["CL.8"] }
        [readers."web/src/lib/tacsim/economy.ts"]
        debts = { functions = ["foldDebtLines", "parseFee"], units = ["CL.37", "CL.41"] }
        [readers."unity/Panels.cs"]
        debts = { functions = ["ParseDebtLines", "ParseFee"], units = ["CL.37"] }
        [readers."crates/mush-net-ssh/src/tui/world_desk.rs"]
        "the panes" = { functions = ["observe_sys_line"], units = ["CL.40"] }
        [hidden."web/src/lib/tacsim/chatOffers.ts"]
        "CL.37" = ["+debts", "+jobs"]
        [hidden."unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUiCommandSanitizer.cs"]
        "CL.37" = ["+debts"]
        [hidden."crates/mush-net-ssh/src/tui/chat_offers.rs"]
        "CL.37" = ["+debts", "+jobs"]
    "##;
    let sources = [
        (
            "web/src/lib/stores/tacsim.svelte.ts",
            r##"
export class TacsimPortStore {
  observeSys(
    line: string,
    isError = false,
  ): void {
    if (UNDER_WAY_RE.test(line) || /docks at/.test(line)) {
      // a comment with .test( in it
      this.docked = true;
    }
    this.seat = SEAT_RE.exec(line);
  }

  refresh(feed: string): void {
    this.at = NOW_RE.exec(feed);
  }
}
"##,
        ),
        (
            "web/src/lib/tacsim/economy.ts",
            r##"
export function foldDebtLines(
  current: readonly string[],
  rawLine: string,
): readonly string[] | null {
  return parseDebtRow(rawLine);
}
function parseDebtRow(line: string): null {
  return null;
}
export function parseFee(words: string): number {
  return 0;
}
"##,
        ),
        (
            "unity/Panels.cs",
            r##"
        public static List<Debt> ParseDebtLines(IReadOnlyList<string> rawLines, out bool none)
        {
        }
        private static (bool? Valid, string Label) ParseFee(string raw)
        {
        }
"##,
        ),
        (
            "crates/mush-net-ssh/src/tui/world_desk.rs",
            "    pub fn observe_sys_line(&mut self, raw: &str) {\n    }\n",
        ),
        (
            "web/src/lib/tacsim/chatOffers.ts",
            r##"
const SILENT_EXACT_OR_PREFIX_VERBS: ReadonlySet<string> = new Set(["+debts"]);
const SILENT_BARE_ONLY_VERBS = new Set([
  "+jobs",
]);
"##,
        ),
        (
            "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUiCommandSanitizer.cs",
            r##"
        public static bool IsBackgroundUiQuery(string command)
        {
                case "+debts":
                    return string.Equals(rest, "show");
                default:
"##,
        ),
        (
            "crates/mush-net-ssh/src/tui/chat_offers.rs",
            "const SILENT_EXACT_OR_PREFIX_VERBS: &[&str] = &[\n    \"+debts\",\n];\n\
             const SILENT_BARE_ONLY_VERBS: &[&str] = &[\n    \"+jobs\",\n];\n",
        ),
    ];
    let sources = sources.map(|(file, text)| (file.to_owned(), text.to_owned()));
    let list = toml::from_str(list).expect("the sample list");
    (list, sources.into())
}

/// The problems of the sample when `old` stands as `new` in `file`.
fn after(file: &str, old: &str, new: &str) -> Vec<String> {
    let (list, mut sources) = sample();
    let text = sources.get_mut(file).expect("a sample file");
    assert!(text.contains(old), "{file} has no {old}");
    *text = text.replacen(old, new, 1);
    problems(&list, &sources)
}

#[track_caller]
fn one_problem(problems: &[String], words: &str) {
    let [problem] = problems else {
        panic!("one problem with `{words}`, not {problems:?}");
    };
    assert!(problem.contains(words), "{problem}");
}

#[test]
fn a_new_reader_fails() {
    let (list, sources) = sample();
    assert_eq!(problems(&list, &sources), Vec::<String>::new());

    let stores = "web/src/lib/stores/tacsim.svelte.ts";
    let economy = "web/src/lib/tacsim/economy.ts";
    let panels = "unity/Panels.cs";
    let desk = "crates/mush-net-ssh/src/tui/world_desk.rs";
    for (file, old, new) in [
        (
            economy,
            "function parseDebtRow",
            "export function parseDebtRow",
        ),
        (
            economy,
            "function parseDebtRow",
            "export const foldFees = (rawLine: string) => null;\nfunction parseDebtRow",
        ),
        (
            economy,
            "function parseDebtRow",
            "export function foldRows<\n  T extends Map<string, Row>,\n>(\n  rawLine: string,\n): T | null {\n}\n\
             function parseDebtRow",
        ),
        (
            stores,
            "refresh(feed: string)",
            "observeReplyLine(feed: string)",
        ),
        (
            desk,
            "    pub fn",
            "    fn parse_rows<T: Into<Row>>(lines: &[String]) {}\n    pub fn",
        ),
        (
            panels,
            "        private",
            "        public (int, int) IngestFeeOutput(string text) => (0, 0);\n        private",
        ),
        // R1-10-02: a list of another spelling, and a string that may be null.
        (
            economy,
            "function parseDebtRow",
            "export function foldFees(rawLines: ReadonlyArray<string>): null {\n}\nfunction parseDebtRow",
        ),
        (
            panels,
            "        private",
            "        public bool ParseFeeLine(string? line) => false;\n        private",
        ),
    ] {
        one_problem(&after(file, old, new), "is not on the list");
    }
    for test in [
        "DOCK_RE.exec(line)",
        "line.match(DOCK_RE)",
        "line.startsWith(\"Docked\")",
        "line.endsWith(\"docked.\")",
        "line.includes(\"docked\")",
        "line.indexOf(\"docked\") > 0",
    ] {
        one_problem(
            &after(
                stores,
                "    this.seat",
                &format!("    this.dock = {test};\n    this.seat"),
            ),
            "`observeSys` tests a text 4 times, and its rows give 3",
        );
    }
    for (file, list) in [
        ("web/src/lib/tacsim/chatOffers.ts", "  \"+jobs\","),
        (
            "crates/mush-net-ssh/src/tui/chat_offers.rs",
            "    \"+jobs\",",
        ),
        (
            "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUiCommandSanitizer.cs",
            "                case \"+debts\":",
        ),
    ] {
        let longer = format!(
            "{list}\n{}",
            list.replace("+jobs", "+tv").replace("+debts", "+tv")
        );
        one_problem(
            &after(file, list, &longer),
            "`+tv` is hidden and is not on the list",
        );
    }
    // A list may stand on one line, and with a type or without one.
    let web = "web/src/lib/tacsim/chatOffers.ts";
    let ssh = "crates/mush-net-ssh/src/tui/chat_offers.rs";
    for (file, old, new) in [
        (
            web,
            ": ReadonlySet<string> = new Set([\"+debts\"])",
            ": ReadonlySet<string> = new Set([\"+debts\", \"+tv\"])",
        ),
        (
            web,
            ": ReadonlySet<string> = new Set([\"+debts\"])",
            " = new Set([\n  \"+debts\",\n  \"+tv\",\n])",
        ),
        (
            web,
            ": ReadonlySet<string> = new Set([\"+debts\"])",
            " = new Set<string>([\"+debts\", \"+tv\"])",
        ),
        (
            ssh,
            ": &[&str] = &[\n    \"+jobs\",\n]",
            ": [&str; 2] = [\"+jobs\", \"+tv\"]",
        ),
    ] {
        one_problem(
            &after(file, old, new),
            "`+tv` is hidden and is not on the list",
        );
    }
    // An empty list does not take the entries of the next array.
    let empty = "const FIRST = new Set();\nconst NEXT = new Set([\n  \"+tv\",\n]);\n";
    assert_eq!(quoted(empty, "const FIRST", "])"), Vec::<&str>::new());
}

#[test]
fn a_reader_below_a_test_only_item_fails() {
    let (list, mut sources) = sample();
    let file = "crates/mush-net-ssh/src/tui/world_desk.rs";
    let desk = sources.get_mut(file).expect("the desk");
    *desk = without_tests(format!(
        "struct Desk {{\n    #[cfg(test)]\n    draws: usize,\n}}\n\
         impl Desk {{\n    fn parse_debts(lines: &[String]) {{\n    }}\n}}\n\
         #[cfg(test)]\nmod tests {{\n    fn parse_sample(lines: &[String]) {{}}\n}}\n\
         impl Desk {{\n{desk}}}\n"
    ));
    one_problem(
        &problems(&list, &sources),
        "`parse_debts` reads the server's text and is not on the list",
    );
}

#[test]
fn renaming_a_pattern_changes_nothing() {
    let file = "web/src/lib/stores/tacsim.svelte.ts";
    let found = after(file, "UNDER_WAY_RE", "SHIP_UNDER_WAY_RE");
    assert_eq!(found, Vec::<String>::new());
}

#[test]
fn a_dead_row_fails() {
    one_problem(
        &after("web/src/lib/tacsim/economy.ts", "parseFee", "feeOf"),
        "\"debts\" names `parseFee`, which is gone",
    );
    one_problem(
        &after(
            "web/src/lib/stores/tacsim.svelte.ts",
            "    this.seat = SEAT_RE.exec(line);\n",
            "",
        ),
        "`observeSys` tests a text 2 times, and its rows give 3",
    );
    one_problem(
        &after("web/src/lib/tacsim/chatOffers.ts", "  \"+jobs\",\n", ""),
        "`+jobs` is on the list and is not hidden",
    );
    let (list, mut sources) = sample();
    sources.remove("crates/mush-net-ssh/src/tui/world_desk.rs");
    one_problem(&problems(&list, &sources), "there is no such file");
}

#[test]
fn a_hidden_command_has_one_unit() {
    let (mut list, sources) = sample();
    let file = "web/src/lib/tacsim/chatOffers.ts";
    let units = list.hidden.get_mut(file).expect("its commands");
    units.insert("CL.40".to_owned(), vec!["+jobs".to_owned()]);
    one_problem(&problems(&list, &sources), "`+jobs` is listed twice");
}

#[test]
fn a_row_names_a_unit_that_has_not_landed() {
    let edited = |unit: &str| {
        let (mut list, sources) = sample();
        for row in list.readers.values_mut().flat_map(BTreeMap::values_mut) {
            if row.units == ["CL.40"] {
                row.units = unit.split_whitespace().map(str::to_owned).collect();
            }
        }
        problems(&list, &sources)
    };
    one_problem(&edited("CL.31"), "CL.31 has landed and left it");
    one_problem(&edited("CL.30 CL.31"), "CL.31 has landed and left it");
    one_problem(&edited("later"), "is no unit that deletes it");
    one_problem(&edited(""), "is no unit that deletes it");
}
