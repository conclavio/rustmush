//! The seats of an operation and its muster, from `campaign` (doc 53 unit CL.58). **Whose a taken seat is stays
//! secret:** no line here says it. The objective and the task are the declarer's own words: they are shown, and
//! nothing is read from them. The twins are the web's `campaignFeeds.ts` and Unity's `TacSimCampaignFeeds.cs`.

use super::super::desk::Clock;
use super::super::desk::{rows_of, span_words};
use super::super::port_feeds::SectionView;
use super::parties::number_in;
use super::*;

fn campaign<'a>(feeds: DeskFeeds<'a>, section: &'static str) -> &'a SectionView {
    feeds.port.view(CAMPAIGN, section, &Params::new())
}

/// The parameter that asks for the muster of `operation`.
pub(super) fn of_operation(operation: &str) -> Params {
    let number = operation.parse::<u64>().ok();
    Params::from_iter(number.map(|number| ("operation".to_owned(), number.into())))
}

// ---- Seats ------------------------------------------------------------------------------------------

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = campaign(feeds, "seats");
    section_rows("Proxy Seats & Crew Call", view, |section| {
        let clock = Clock::of(section, feeds.now);
        let driven = rows_of(section.data()).find(|row| row["state"] == "driving");
        list_rows(section.data(), "No seats are offered to you.", |row| {
            Some(seat(row, driven, &clock))
        })
    })
}

/// When the last offer ran out that the list still has. That of a driven seat ends nothing.
pub(super) fn ran_out(feeds: DeskFeeds<'_>) -> Option<i64> {
    let SectionView::Data(section) = campaign(feeds, "seats") else {
        return None;
    };
    let clock = Clock::of(section, feeds.now);
    let rows = rows_of(section.data()).filter(|row| row["state"] != "driving");
    let left = rows.filter_map(|row| clock.to_ic(&row["expires_ic"]));
    let ends = left.map(|left| feeds.now.saturating_add(left));
    ends.filter(|end| *end <= feeds.now).max()
}

/// A text that can be empty, and a name whose thing can be gone by now.
pub(super) fn text(row: &Value, key: &str, none: &str) -> String {
    match row.get(key) {
        Some(value) if value.is_null() || value == "" => none.to_owned(),
        _ => word(row, key),
    }
}

/// A seat's unit and its station.
fn at(row: &Value) -> String {
    let unit = text(row, "unit_name", "a unit that is gone");
    format!("{unit} · {}", word(row, "station"))
}

/// Nobody can accept a seat again that they gave up.
pub(super) fn gives_up(row: &Value) -> String {
    format!("Give up your seat at {} for good", at(row))
}

fn seat<'a>(row: &Value, driven: Option<&Value>, clock: &Clock) -> FeedRow<'a> {
    let (title, operation, id) = (at(row), word(row, "operation_id"), word(row, "seat_id"));
    let command = |verb: &str| {
        let (operation, seat) = (row["operation_id"].as_u64()?, row["seat_id"].as_u64()?);
        Some(format!("+seat/{verb} op{operation}/seat{seat}"))
    };
    let mut detail = vec![
        format!(
            "Whoever has it directs {}.",
            text(row, "npc_name", "an NPC that is gone")
        ),
        format!("The task: {}", text(row, "mission_order", "none")),
        format!("Seat {id} of operation #{operation}."),
    ];
    let state = row["state"].as_str();
    // A driven seat stays when its offer runs out.
    let gate = match state {
        Some("open") => Some("can_accept"),
        Some("yours") => Some("can_activate"),
        _ => None,
    };
    if let Some(gate) = gate {
        // The lock of the roster keeps it. An offer that ran out after the answer is asked for again.
        let is_kept = row[gate] == true && clock.had_passed_ic(&row["expires_ic"]);
        detail.push(match clock.to_ic(&row["expires_ic"]) {
            None => format!("The offer runs out at an {UNKNOWN} time."),
            Some(left) if left > 0 => format!("The offer runs out in {}.", span_words(left)),
            Some(_) if is_kept => {
                "The offer has run out, but the locked roster keeps this seat open to you."
                    .to_owned()
            }
            Some(_) => "The offer has run out.".to_owned(),
        });
    }
    let (state, act) = match state {
        Some("open") => {
            let accept = format!("Accept the seat at {title}");
            let gate = Gate::of(row, "can_accept");
            ("open".to_owned(), sends(gate, accept, command("accept")))
        }
        Some("yours") => {
            // Nobody drives two seats, and one that is given up does not come back.
            let gives_up = driven.map_or_else(String::new, |seat| {
                format!(", and give up your seat at {} for good", at(seat))
            });
            let activate = format!("Activate the seat at {title}{gives_up}");
            let act = sends(Gate::of(row, "can_activate"), activate, command("activate"));
            ("yours, not active yet".to_owned(), act)
        }
        Some("driving") => {
            let act = sends(
                Gate::of(row, "can_leave"),
                gives_up(row),
                Some("+seat/leave".to_owned()),
            );
            ("you drive it".to_owned(), act)
        }
        _ => (word(row, "state"), RowAct::Read),
    };
    FeedRow {
        key: format!("seat {operation}/{id}"),
        label: format!("{} {state}", column(&title, 60)),
        title,
        act,
        detail: Box::new(move || detail.iter().cloned().map(Line::raw).collect()),
    }
}

// ---- The muster -------------------------------------------------------------------------------------

/// The operations whose plan the player reads, and under the one that is `opened` its muster.
pub(super) fn muster_lines<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let view = campaign(feeds, "operations");
    let ship = match feeds.port.view(FLEET, "hulls", &Params::new()) {
        SectionView::Data(section) => {
            rows_of(section.data()).find(|hull| hull["is_commanded"] == true)
        }
        _ => None,
    };
    section_rows("Operation Muster & Roster Lock", view, |section| {
        let header = section.frame();
        let is_staff = header.get("max_live").is_some_and(Value::is_null);
        let empty = "You take part in no operation.";
        grouped_rows(section.data(), empty, |row| {
            if !has_muster(row) {
                return Vec::new();
            }
            let mut lines = operation(row, ship, is_staff);
            let id = row["id"].as_u64().map(|id| id.to_string());
            if let Some(id) = id.filter(|id| opened == Some(id)) {
                let view = feeds.port.view(CAMPAIGN, "muster", &of_operation(&id));
                let title = format!("Muster of Operation #{id}");
                lines.extend(section_rows(title, view, |section| {
                    muster(section.data(), row)
                }));
            }
            lines
        })
    })
}

/// Whether the player may read who crews it: they read its plan. One that is over needs none.
fn has_muster(row: &Value) -> bool {
    row["lens"] == "plan" && !matches!(row["state"].as_str(), Some("resolved" | "aborted"))
}

/// Only its declarer moves the roster, and only they and staff read the terms.
fn moves_roster(row: &Value) -> bool {
    row.get("terms").is_none_or(|terms| !terms.is_null())
}

fn count(row: &Value, key: &str, one: &str, more: &str) -> String {
    if row[key] == 1 {
        format!("1 {one}")
    } else {
        format!("{} {more}", word(row, key))
    }
}

/// A captain commits their ship, and staff any unit: the header has no `max_live` for them.
fn operation<'a>(row: &'a Value, ship: Option<&Value>, is_staff: bool) -> Vec<DeskLine<'a>> {
    let id = word(row, "id");
    let units = row["units"].as_array();
    let own = units.map_or_else(|| UNKNOWN.to_owned(), |all| all.len().to_string());
    let detail = [
        word(row, "objective"),
        format!(
            "{} in it, {own} of them yours.",
            count(row, "unit_count", "unit", "units")
        ),
    ];
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("operation {id}"),
        label: format!(
            "{} {} {}",
            column(&format!("Operation #{id}:"), 18),
            column(&detail[0], 60),
            word(row, "state"),
        ),
        title: format!("Operation #{id}"),
        act: row["id"].as_u64().map_or(RowAct::Read, |id| RowAct::Open {
            id: id.to_string(),
            what: "Show its muster",
        }),
        detail: Box::new(move || detail.iter().cloned().map(Line::raw).collect()),
    })];
    let is_in =
        |ship: &Value| units.is_some_and(|all| all.iter().any(|of| of["id"] == ship["hull_id"]));
    let Some(ship) = ship.filter(|ship| !is_in(ship) && moves_roster(row)) else {
        return lines;
    };
    let hull = word(ship, "hull_name");
    if is_staff || ship["is_captain"] == true {
        let numbers = row["id"].as_u64().zip(number_in(&ship["hull_id"]));
        let command = numbers.map(|(id, ship)| format!("@op/join op{id}={ship}"));
        let act = format!("Commit the {hull} to operation #{id}");
        lines.push(act_row(
            format!("commit {id}"),
            act.clone(),
            sends(Gate::of(row, "can_join"), act, command),
            vec![format!("The {hull}, which you command, is not in it.")],
        ));
    } else if ship["is_captain"] == false {
        // An organization's ship in port with nothing filed. She is not named among the player's when she is in it.
        lines.push(DeskLine::Note(note(&format!(
            "The {hull} has no captain now. File a passage for her, and you can commit her until she docks."
        ))));
    }
    lines
}

/// `operation` is its row in the list.
fn muster<'a>(row: &'a Value, operation: &Value) -> Vec<DeskLine<'a>> {
    let id = word(row, "operation_id");
    let locked = row["is_locked"].as_bool();
    let roster = match locked {
        Some(true) => "roster locked".to_owned(),
        Some(false) => "roster open".to_owned(),
        None => format!("roster: {UNKNOWN}"),
    };
    let vacancies = count(row, "vacancies", "vacancy", "vacancies");
    let mut lines = vec![DeskLine::Note(note(&format!("{roster}, {vacancies}")))];
    let has_unit = operation["units"]
        .as_array()
        .is_none_or(|all| !all.is_empty());
    let empty = if !has_unit {
        "None of your units is in it."
    } else {
        "None of your units in it has a station yet. A ship has one once her captain gives it to somebody with \
         +helm/station."
    };
    lines.extend(grouped_rows(&row["slots"], empty, |slot| {
        // In the words of `+muster`.
        let filled = match slot["filled_by"].as_str() {
            Some("player") => "a player character".to_owned(),
            Some("human_directed_npc") => "a human-directed NPC".to_owned(),
            Some("ai_npc") => "an AI-controlled NPC".to_owned(),
            _ => word(slot, "filled_by"),
        };
        let unit = text(&slot["unit"], "name", "a unit that is gone");
        let station = word(slot, "station");
        // A row, and no note: the list scrolls with the cursor alone, and there can be 64.
        vec![act_row(
            format!("slot {}/{station}", word(&slot["unit"], "id")),
            format!("{unit} · {station}: {filled}"),
            RowAct::Read,
            Vec::new(),
        )]
    }));
    lines.push(DeskLine::Note(note(
        "Nothing says when somebody sits down or leaves. r: refresh looks again.",
    )));
    // It cannot be opened again.
    if locked != Some(true) && moves_roster(operation) {
        let lock = row["operation_id"].as_u64();
        let act = format!("Lock the roster of operation #{id} for good");
        lines.push(act_row(
            format!("lock {id}"),
            "Lock Roster".to_owned(),
            sends(
                Gate::of(row, "can_lock"),
                act,
                lock.map(|id| format!("+muster/lock op{id}")),
            ),
            Vec::new(),
        ));
    }
    lines
}
