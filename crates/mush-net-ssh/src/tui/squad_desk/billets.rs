//! The stations that the player has a seat at, from `port.operations` (doc 53 unit CL.38a).

use super::*;

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(OPERATIONS, "stations", &Params::new());
    section_rows("Control Billets", view, |section| {
        grouped_rows(section.data(), "You hold no billets.", billet)
    })
}

/// The unit's number and the station, as the commands take them.
fn place(row: &Value) -> Option<String> {
    let (unit, station) = (row["unit_id"].as_str()?, row["station"].as_str()?);
    let digits = unit.strip_prefix('#')?;
    let plain = |b: u8| b.is_ascii_alphanumeric() || b"_.-".contains(&b);
    let known = !digits.is_empty()
        && digits.bytes().all(|b| b.is_ascii_digit())
        && !station.is_empty()
        && station.bytes().all(plain);
    known.then(|| format!("{unit}/{station}"))
}

fn billet(row: &Value) -> Vec<DeskLine<'_>> {
    let key = format!("{}/{}", word(row, "unit_id"), word(row, "station"));
    let title = format!("{}, {}", word(row, "unit_name"), word(row, "station"));
    let focused = row["is_focused"].as_bool();
    // The seat of a crew member whom the player directs. Its three gates are false.
    let directs = row.get("directs_id").is_some_and(|id| !id.is_null());
    let what = if directs {
        format!("you direct {}", word(row, "directs_name"))
    } else {
        match row.get("role") {
            Some(Value::Null) => "the unit has no such station".to_owned(),
            _ => format!("role: {}", word(row, "role")),
        }
    };
    let mark = if focused == Some(true) {
        " [focused]"
    } else {
        ""
    };
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("billet {key} {directs}"),
        label: format!("{title}: {what}{mark}"),
        title: title.clone(),
        act: RowAct::Read,
        detail: Box::new(move || vec![Line::raw(what.clone())]),
    })];
    if directs {
        let leave = Some("+seat/leave".to_owned());
        lines.push(act_row(
            format!("leave {key}"),
            "Leave the seat".to_owned(),
            sends(Gate::Open, seats::gives_up(row), leave),
            Vec::new(),
        ));
        return lines;
    }
    let mut act = |verb: &str, act: &str, gate: Gate, command: Option<String>| {
        if gate != Gate::NotOffered {
            lines.push(act_row(
                format!("{verb} {key}"),
                act.to_owned(),
                sends(gate, act.to_owned(), command),
                Vec::new(),
            ));
        }
    };
    let at = place(row);
    let on = |verb: &str| at.as_ref().map(|at| format!("{verb} {at}"));
    if focused == Some(true) {
        let release = Some("+focus/release".to_owned());
        act("unfocus", "Release the focus", Gate::Open, release);
    } else {
        let gate = Gate::of(row, "can_focus");
        act("focus", "Take control", gate, on("+focus"));
    }
    // The server knows these two only for the station that the player drives.
    if focused != Some(false) {
        let gate = Gate::of(row, "can_handoff");
        act("handoff", "Request a handoff", gate, on("@station/handoff"));
        let gate = Gate::of(row, "can_release");
        let give_up = "Give up your control of the station";
        act("release", give_up, gate, on("@station/release"));
    }
    lines
}
