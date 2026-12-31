//! `content-pr <step> <set.json> <checkout>` — put a studio's set into the repository: `docs/ops.md`,
//! "Content pull requests".
//!
//! The answer goes to the standard output as JSON, for the studio client that made the set. What a person
//! should read goes to the standard error.

#![deny(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

use std::io::Read as _;
use std::path::Path;
use std::process::ExitCode;

use mush_content_pr::{Step, apply_content_bundle, run};

const USAGE: &str = "Usage: content-pr <step> <set.json, or - for the standard input> <checkout>
  preflight  compare the set with the base branch
  dry-run    show the diff
  commit     commit the set to a new branch of the checkout
  push       commit, push the branch and open the pull request
  apply      write the files into the checkout itself, and run no git";

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let [step, bundle, checkout] = args.as_slice() else {
        eprintln!("{USAGE}");
        return ExitCode::from(2);
    };
    let checkout = Path::new(checkout);
    let step = match step.as_str() {
        "preflight" => Some(Step::Preflight),
        "dry-run" => Some(Step::DryRun),
        "commit" => Some(Step::Commit),
        "push" => Some(Step::Push),
        "apply" => None,
        _ => {
            eprintln!("{USAGE}");
            return ExitCode::from(2);
        }
    };
    let done = read(bundle).and_then(|text| match step {
        Some(step) => answer(step, &text, checkout),
        None => apply(&text, checkout),
    });
    match done {
        Ok(()) => ExitCode::SUCCESS,
        Err(reason) => {
            eprintln!("{reason}");
            ExitCode::FAILURE
        }
    }
}

fn read(bundle: &str) -> Result<String, String> {
    if bundle == "-" {
        let mut text = String::new();
        return std::io::stdin()
            .read_to_string(&mut text)
            .map(|_| text)
            .map_err(|err| format!("The standard input cannot be read: {err}."));
    }
    std::fs::read_to_string(bundle).map_err(|err| format!("`{bundle}` cannot be read: {err}."))
}

fn answer(step: Step, bundle: &str, checkout: &Path) -> Result<(), String> {
    let answer = tokio::runtime::Builder::new_current_thread()
        .enable_all()
        .build()
        .map_err(|err| err.to_string())?
        .block_on(run(step, bundle, checkout));
    println!("{:#}", answer.body);
    let words = |key: &str| answer.body.get(key).and_then(|value| value.as_str());
    if !answer.ok {
        return Err(words("error").unwrap_or("Refused.").to_owned());
    }
    let rows = |key: &str| answer.body.get(key).and_then(|value| value.as_array());
    for note in rows("notes")
        .into_iter()
        .flatten()
        .filter_map(|n| n.as_str())
    {
        eprintln!("note: {note}");
    }
    for file in rows("files").into_iter().flatten() {
        let part = |key: &str| file.get(key).and_then(|v| v.as_str()).unwrap_or_default();
        eprintln!("{}: {}: {}", part("status"), part("path"), part("detail"));
    }
    for (key, before) in [
        ("base_stale", "note"),
        ("pr_url", "pull request"),
        ("pr_error", "no pull request"),
        ("next_command", "what is left to run"),
    ] {
        if let Some(text) = words(key).filter(|text| !text.is_empty()) {
            eprintln!("{before}: {text}");
        }
    }
    if answer.body.get("ok").and_then(serde_json::Value::as_bool) == Some(false) {
        return Err("The set cannot go into a pull request as it is.".to_owned());
    }
    Ok(())
}

fn apply(bundle: &str, checkout: &Path) -> Result<(), String> {
    let applied = apply_content_bundle(bundle, checkout)?;
    for path in &applied.written {
        println!("wrote {path}");
    }
    for path in &applied.unchanged {
        println!("unchanged {path}");
    }
    for note in &applied.notes {
        println!("note: {note}");
    }
    Ok(())
}
