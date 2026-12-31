//! The `simulator_history` section of `port.trade`: what `SIM HISTORY` tells the reader where they are.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::arena::state::PartyId;
use crate::match_::{HistoryRow, MatchBook, lobby, outcome_words, replay, ship_sim};

/// The `simulator_history` section: `matches` for a reader in the simulator center, `runs` for one
/// in a ship's own bay, and null anywhere else.
///
/// A match's row is its public outcome, as [`crate::match_::history_lines`] has it: no pilot's name,
/// no unit's number and never the seed.
pub(super) fn build_simulator_history_section(w: &World, actor: ObjId) -> Value {
    if ship_sim::in_ship_sim_context(w, actor) {
        let Some(runs) = ship_sim::recent_runs(w, actor) else {
            return Value::Null;
        };
        let runs: Vec<Value> = runs
            .map(|run| {
                json!({
                    "label": run.label,
                    "outcome": run.outcome,
                    "elapsed_ms": run.elapsed_ms,
                    "score": run.score,
                })
            })
            .collect();
        return json!({ "matches": null, "runs": runs });
    }
    if lobby::outside_centre(w, actor).is_err() {
        return Value::Null;
    }
    let matches: Vec<Value> = w
        .module_state::<MatchBook>()
        .into_iter()
        .flat_map(MatchBook::history)
        .map(|row| match_json(w, actor, row))
        .collect();
    json!({ "matches": matches, "runs": null })
}

fn match_json(w: &World, actor: ObjId, row: &HistoryRow) -> Value {
    let blocked = replay::replay_gate(w, actor, row.id).err();
    json!({
        "match_id": row.id.0,
        "outcome": row.outcome.as_str(),
        "outcome_text": outcome_words(row.outcome, &row.reason),
        "mode": row.mode.map(|mode| mode.as_str()),
        "arena_ms": row.arena_ms,
        "red_count": row.side_size(PartyId::RED),
        "blue_count": row.side_size(PartyId::BLUE),
        "ended_utc": row.ended_ms / 1_000,
        "you_flew": row.pilot_unit(actor).is_some(),
        "can_replay": blocked.is_none(),
        "replay_blocked_text": blocked,
    })
}
