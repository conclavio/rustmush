//! **Long files**: no source file passes 10,000 lines (doc 53 unit CL.15,
//! ruling Q-53-27).
//!
//! What it reads: every `.rs` file of a crate, every `.ts`, `.svelte` and
//! `.css` file under `web/src/`, and every `.cs` file under
//! `unity/Assets/_TacSim/Scripts/`, tests included. The files that were longer
//! when the rule came each have a row in `long-files.toml`, with the most
//! lines that the file may have. A row is an upper bound: a file that shrinks
//! passes, whatever its row says. A row may only be lowered.

use std::collections::BTreeMap;
use std::path::Path;

use mush_contract_tests::scan;

/// The most lines a source file may have.
const LIMIT: usize = 10_000;

const LIST: &str = "crates/mush-contract-tests/long-files.toml";

/// How to put a failure right: the same words for each file that is too long.
const WHAT_TO_DO: &str = "Put new code and new tests in a file of their own, or move a part out. \
     A row in the list may only be lowered: when a file has shrunk, set its row to the new count, and \
     take the row out at 10,000 lines or fewer. Do not raise a row or add one (doc 53, ruling Q-53-27)";

/// Every source file's line count, by its path from the root.
fn measure(root: &Path) -> BTreeMap<String, usize> {
    let mut sources: Vec<_> = scan::crate_dirs(root)
        .iter()
        .flat_map(|dir| scan::files(dir, &["rs"], &["target"]))
        .collect();
    sources.extend(scan::files(
        &root.join("web/src"),
        &["ts", "svelte", "css"],
        &[],
    ));
    sources.extend(scan::files(
        &root.join("unity/Assets/_TacSim/Scripts"),
        &["cs"],
        &[],
    ));
    sources
        .iter()
        .map(|path| {
            let bytes = std::fs::read(path).unwrap_or_else(|e| panic!("{}: {e}", path.display()));
            let lines = bytes.split_inclusive(|b| *b == b'\n').count();
            (scan::relative(root, path), lines)
        })
        .collect()
}

/// The files that are longer than the limit, or than their row where they have one.
fn too_long(files: &BTreeMap<String, usize>, rows: &BTreeMap<String, usize>) -> Vec<String> {
    files
        .iter()
        .filter_map(|(path, &lines)| match rows.get(path) {
            None if lines > LIMIT => Some(format!(
                "{path} has {lines} lines, and {LIMIT} is the most that a file may have"
            )),
            Some(&row) if lines > row.max(LIMIT) => Some(format!(
                "{path} has {lines} lines, and its row allows {row}"
            )),
            _ => None,
        })
        .collect()
}

#[test]
fn no_source_file_passes_the_limit_or_its_row() {
    let root = scan::repo_root();
    let text = std::fs::read_to_string(root.join(LIST)).expect("the list of long files");
    let list: BTreeMap<String, BTreeMap<String, usize>> =
        toml::from_str(&text).unwrap_or_else(|e| panic!("{LIST}: {e}"));
    let files = measure(&root);
    for part in ["crates/", "web/src/", "unity/"] {
        assert!(
            files.keys().any(|path| path.starts_with(part)),
            "no source file under {part}"
        );
    }
    let found = too_long(&files, &list["files"]);
    assert!(
        found.is_empty(),
        "source files that are too long:\n  {}\n{WHAT_TO_DO}. The list is {LIST}.",
        found.join("\n  ")
    );
}

#[test]
fn a_row_is_an_upper_bound_and_a_new_long_file_is_refused() {
    let rows = BTreeMap::from([("old.rs".to_owned(), 12_000)]);
    for (path, lines, want) in [
        ("old.rs", 12_000, None),
        ("old.rs", 11_000, None),
        ("old.rs", 900, None),
        ("old.rs", 12_001, Some("its row allows 12000")),
        ("new.rs", LIMIT, None),
        (
            "new.rs",
            LIMIT + 1,
            Some("10000 is the most that a file may have"),
        ),
    ] {
        let got = too_long(&BTreeMap::from([(path.to_owned(), lines)]), &rows);
        match want {
            None => assert!(got.is_empty(), "{path} at {lines}: {got:?}"),
            Some(want) => assert!(
                got.len() == 1 && got[0].contains(want),
                "{path} at {lines}: {got:?}"
            ),
        }
    }
}
