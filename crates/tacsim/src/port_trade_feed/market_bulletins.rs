//! The `market_bulletins` section of `port.trade`.

use mush_core::World;
use serde_json::{Value, json};

/// The `market_bulletins` section: the daily bulletin, which marks the port the reader stands in.
pub(super) fn build_bulletins_section(w: &World, venue_word: Option<&str>) -> Value {
    json!(crate::port::bulletin::project_bulletin_json(w, venue_word))
}
