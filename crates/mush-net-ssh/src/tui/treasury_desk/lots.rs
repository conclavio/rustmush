//! The lots of goods in the player's vaults.

use super::*;

/// The most lots that one merge takes.
const MERGE_MOST: usize = 16;

/// The word of a lot as the commands take it.
fn lot_word(row: &Value) -> Option<&str> {
    let lot = row["lot"].as_str()?;
    let hex = lot.strip_prefix("lot#")?;
    let is_hex = |b: u8| matches!(b, b'0'..=b'9' | b'a'..=b'f');
    (hex.len() == 16 && hex.bytes().all(is_hex)).then_some(lot)
}

pub(super) fn lot<'a>(row: &'a Value, list: &'a Value) -> Vec<DeskLine<'a>> {
    let own = lot_word(row);
    let what = format!(
        "{} × {}, grade {}",
        word(row, "quantity"),
        word(row, "good_label"),
        word(row, "grade"),
    );
    let mut lines = vec![format!(
        "{}, in {}{}.",
        word(row, "lot"),
        word(row, "vault_name"),
        whose(row, "", |name| format!(", of {name}")),
    )];
    match row.get("is_listed") {
        Some(Value::Bool(true)) => lines.push("A listing that sells it holds it.".to_owned()),
        Some(Value::Bool(false)) => {}
        Some(Value::Null) => {
            lines.push("Whether a listing holds it cannot be read.".to_owned());
        }
        _ => lines.push(format!("Whether a listing holds it is {UNKNOWN}.")),
    }
    match row.get("lost_ship_id") {
        Some(Value::Null) => {}
        Some(_) => lines.push("It is aboard a lost ship.".to_owned()),
        None => lines.push(format!("Whether it is aboard a lost ship is {UNKNOWN}.")),
    }
    let alike = |other: &&Value| {
        let same = |key: &str| row.get(key).is_some() && row.get(key) == other.get(key);
        !std::ptr::eq(*other, row)
            && other["can_merge"] == true
            && ["vault_id", "good", "grade"].into_iter().all(same)
    };
    let others = rows_of(list).filter(alike).filter_map(lot_word);
    let others: Vec<&str> = others.take(MERGE_MOST - 1).collect();
    let merge = match Gate::of(row, "can_merge") {
        Gate::Open if others.is_empty() => {
            let why = "The lot to merge it with is not in the list.";
            act(
                "Merge",
                Gate::Shut(why.to_owned()),
                None,
                String::new(),
                true,
            )
        }
        Gate::Open => {
            let command = own.map(|own| format!("@inv/merge {own},{}", others.join(",")));
            let label = format!("Merge with {} Alike", others.len());
            act(label.clone(), Gate::Open, command, label, true)
        }
        gate => act("Merge", gate, None, String::new(), true),
    };
    // How many go into the new lot is the player's to type.
    let split = match Gate::of(row, "can_split") {
        Gate::NotOffered => None,
        gate => Some(Act {
            label: "Split".to_owned(),
            does: RowAct::Fill {
                gate: match (&gate, own) {
                    (Gate::Open, None) => {
                        Gate::Shut("The server did not say which one it is.".to_owned())
                    }
                    _ => gate,
                },
                act: "Say in the input box how many to split off",
                line: format!("@inv/split {}=", own.unwrap_or_default()),
            },
        }),
    };
    let dissolve = act(
        "Dissolve",
        Gate::of(row, "can_dissolve"),
        own.map(|own| format!("@inv/dissolve {own}")),
        format!("Turn {what} into a mere quantity"),
        true,
    );
    let acts = [split, merge, dissolve].into_iter().flatten();
    card(&word(row, "lot"), what, lines, acts)
}
