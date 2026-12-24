//! # mush-content-pr
//!
//! The way of studio work to the repository (doc 53, Q-53-23). A studio client gives out a **set**, one
//! JSON file with the edited files and the text that each edit started from. The program of this crate,
//! `content-pr`, applies it to the checked-out text, commits it, and opens the pull request.
//!
//! It is a program and no part of the game: the server that faces the internet has no route to a
//! checkout and holds no credential for one. `docs/ops.md`, "Content pull requests", says who runs it,
//! where, and with what.

#![deny(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

mod bundle;
mod content_text;
mod pull_request;

pub use bundle::{AppliedBundle, apply_content_bundle};
pub use pull_request::{Answer, Step, run};
