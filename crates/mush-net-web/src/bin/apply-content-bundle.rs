//! `apply-content-bundle <bundle.json> <checkout>` — put a studio's downloaded edits into a checkout.
//!
//! It changes only the edited lines, and stops before it writes when a file there is not the one that the
//! author started from. It runs no git and opens no pull request: `docs/ops.md`, "Content pull requests".

#![deny(
    clippy::unwrap_used,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

use std::path::Path;
use std::process::ExitCode;

fn main() -> ExitCode {
    let args: Vec<_> = std::env::args_os().skip(1).collect();
    let [bundle, checkout] = args.as_slice() else {
        eprintln!("Usage: apply-content-bundle <content-studio-pr-bundle.json> <checkout>");
        return ExitCode::from(2);
    };
    let applied = std::fs::read_to_string(bundle)
        .map_err(|err| format!("`{}` cannot be read: {err}.", Path::new(bundle).display()))
        .and_then(|text| mush_net_web::apply_content_bundle(&text, Path::new(checkout)));
    match applied {
        Ok(applied) => {
            for path in &applied.written {
                println!("wrote {path}");
            }
            for path in &applied.unchanged {
                println!("unchanged {path}");
            }
            for note in &applied.notes {
                println!("note: {note}");
            }
            ExitCode::SUCCESS
        }
        Err(reason) => {
            eprintln!("{reason}");
            ExitCode::FAILURE
        }
    }
}
