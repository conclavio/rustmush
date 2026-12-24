//! The player's rigs, the bay that `+tv` reads and what Occator leases, from `port.operations` (doc 53 unit
//! CL.38a).

use super::super::desk::span_words;
use super::super::trade_desk::format_minor_credits;
use super::*;

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(OPERATIONS, "rigs", &Params::new());
    section_rows("Rigs", view, |section| {
        let list = section.data();
        let mut lines = vec![DeskLine::Note(note(&bay(list)))];
        let first = settles(list);
        lines.extend(grouped_rows(list, "You have no rig.", |row| {
            rig(row, first.as_ref())
        }));
        lines.push(quiet(list));
        lines.push(DeskLine::Heading("Occator's Leases".into()));
        match list["lease_offers"].as_array() {
            None => lines.push(DeskLine::Note(note("What Occator leases is unknown."))),
            Some(offers) => lines.extend(offers.iter().map(|row| offer(row, first.as_ref()))),
        }
        lines
    })
}

/// The slots of the bay that `+tv` reads, or why it reads none.
fn bay(list: &Value) -> String {
    let bay = match list.get("bay") {
        None => return format!("The bay: {UNKNOWN}"),
        Some(Value::Null) => {
            let why = list["bay_blocked_text"].as_str();
            return clean(why.unwrap_or("There is no bay here."));
        }
        Some(bay) => bay,
    };
    let slots = bay["slots"].as_array().map(|slots| {
        let slots = slots.iter().map(|slot| {
            let mark = word(slot, "mark");
            let has = match slot["holder"].as_str() {
                Some("empty") => "empty".to_owned(),
                Some("own") => format!("{mark}, yours"),
                Some("unlisted") => format!("{mark}, in no lease that can be read"),
                Some("other") => format!("{mark}, somebody else's"),
                _ => UNKNOWN.to_owned(),
            };
            format!("{} {has}", word(slot, "slot"))
        });
        slots.collect::<Vec<_>>().join("; ")
    });
    format!(
        "The bay of the {}: {}.",
        word(bay, "hull_name"),
        slots.unwrap_or_else(|| UNKNOWN.to_owned())
    )
}

fn tonnes(kg: i64) -> String {
    #[expect(clippy::cast_precision_loss, reason = "a load is some tonnes")]
    let tonnes = (kg as f64 / 10.0).round() / 100.0;
    tonnes.to_string()
}

/// Where the lease stands, in the order in which `+tv` says it.
fn lease(row: &Value) -> String {
    if row["standing"] == "title" {
        return "yours by title, no lease".to_owned();
    }
    if row["lease_ended"] == true {
        return "its lease has ended: hand it back".to_owned();
    }
    if row["status"] == "forfeit" {
        return "its deposit is forfeit: hand it back".to_owned();
    }
    if row["past_term"] == true {
        let owed = word(row, "owed_text");
        return format!("past its term: you owe {owed} at your next lease or return");
    }
    match row["remaining_term_ic_secs"].as_i64() {
        Some(left) if row["past_term"] == false && row["lease_ended"] == false => {
            format!("leased for {} more (IC)", span_words(left))
        }
        _ => format!("lease: {UNKNOWN}"),
    }
}

fn hopper(row: &Value) -> Option<String> {
    if row.get("hopper_kg").is_some_and(Value::is_null) {
        return None;
    }
    let load = row["hopper_kg"].as_i64();
    let load = load.zip(row["hopper_capacity_kg"].as_i64());
    Some(load.map_or_else(
        || format!("hopper {UNKNOWN}"),
        |(load, room)| format!("hopper {} of {} t", tonnes(load), tonnes(room)),
    ))
}

/// The name of a rig in a sentence.
fn rig_name(row: &Value) -> String {
    let mark = word(row, "mark");
    match row["slot"].as_u64() {
        Some(slot) => format!("rig {slot} ({mark})"),
        None => mark,
    }
}

/// Why a lease or a return is off without a [`Settles`].
const UNSETTLED: &str = "It is not known what Occator takes first for rigs past their term.";

/// What a lease and a return take before anything else: what the player owes for each of their rigs past
/// its term.
struct Settles {
    owed_minor: i64,
    /// None when nothing is owed.
    words: Option<String>,
}

/// `None` when the list does not tell all of it.
fn settles(list: &Value) -> Option<Settles> {
    if list["truncated"] == true || list["record_unreadable"] == true {
        return None;
    }
    let (mut owed_minor, mut each) = (0_i64, Vec::new());
    for row in list["rows"].as_array()? {
        // Null is the word for a rig that is held by title.
        let past_term = row.get("past_term")?;
        if past_term.is_null() || !past_term.as_bool()? {
            continue;
        }
        owed_minor = owed_minor.checked_add(row["owed_minor"].as_i64()?)?;
        let owed = clean(row["owed_text"].as_str()?);
        each.push(format!("{owed} for {}", rig_name(row)));
    }
    let words = (!each.is_empty()).then(|| {
        format!(
            "First Occator takes what you owe for rigs past their term: {}. It keeps the deposit of each \
             that your account cannot pay for.",
            each.join(", ")
        )
    });
    Some(Settles { owed_minor, words })
}

fn rig<'a>(row: &'a Value, first: Option<&Settles>) -> Vec<DeskLine<'a>> {
    let slot = row["slot"].as_u64();
    let mark = word(row, "mark");
    let rig = rig_name(row);
    let title = slot.map_or_else(
        || format!("Rig: {mark}"),
        |slot| format!("Rig {slot}: {mark}"),
    );
    let tells = |key: &str| !row.get(key).is_some_and(Value::is_null);
    let charge = tells("charge_pct").then(|| format!("{}% charge", word(row, "charge_pct")));
    let place = tells("where").then(|| {
        row.get("where")
            .map_or_else(|| UNKNOWN.to_owned(), |place| word(place, "text"))
    });
    let unload = (row["queued_unload"] == true)
        .then(|| "it empties into the hold as soon as there is room".to_owned());
    let posture = tells("posture").then(|| format!("posture: {}", word(row, "posture")));
    let detail = [place, hopper(row), unload, posture];
    let detail = detail.into_iter().flatten().collect::<Vec<_>>().join(", ");
    let key = word(row, "tv_id");
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("rig {key}"),
        label: format!(
            "{title}, of the {} {} {}",
            word(row, "hull_name"),
            charge.unwrap_or_default(),
            lease(row)
        ),
        title,
        act: RowAct::Read,
        detail: Box::new(move || vec![Line::raw(detail.clone())]),
    })];
    let command = |words: &str| slot.map(|slot| format!("+tv/{slot} {words}"));
    // Null for a lease that is over: the rig is somebody else's by then.
    if !row.get("cab").is_some_and(Value::is_null) {
        let cab = &row["cab"];
        let inside = cab["is_inside"].as_bool();
        for (verb, label, there) in [("board", "Board", true), ("leave", "Leave", false)] {
            if inside == Some(there) {
                continue;
            }
            let act = format!("{label} the cab of {rig}");
            let gate = Gate::of(cab, &format!("can_{verb}"));
            lines.push(act_row(
                format!("{verb} {key}"),
                act.clone(),
                sends(gate, act, command(verb)),
                Vec::new(),
            ));
        }
    }
    let terms = return_terms(&row["return_terms"]);
    let gate = match (Gate::of(row, "can_return"), &terms) {
        // Nobody gives up what they were not told of (Q-53-7).
        (Gate::Open, None) => {
            Gate::Shut("The server did not say what the return costs.".to_owned())
        }
        (Gate::Open, _) if first.is_none() => Gate::Shut(UNSETTLED.to_owned()),
        (gate, _) => gate,
    };
    if gate != Gate::NotOffered {
        let act = format!("Hand {rig} back to Occator");
        lines.push(act_row(
            format!("return {key}"),
            act.clone(),
            sends(gate, act, command("lease return go")),
            terms
                .into_iter()
                .chain(first.and_then(|first| first.words.clone()))
                .collect(),
        ));
    }
    lines
}

/// What a return comes to, or `None` when the server did not say all of it.
pub(super) fn return_terms(terms: &Value) -> Option<String> {
    let debt = terms["debt_minor"].as_i64()?;
    let write_off = terms["is_write_off"].as_bool()?;
    let restoration = terms.get("restoration_minor")?;
    let owes = if debt > 0 {
        format!(" You still owe {}.", word(terms, "debt_text"))
    } else {
        String::new()
    };
    if write_off {
        return Some(format!(
            "It is a wreck and will not come back: Occator keeps the deposit.{owes}"
        ));
    }
    if restoration.is_null() {
        return Some(format!(
            "It is past repair: Occator keeps the deposit.{owes}"
        ));
    }
    let released = terms["deposit_released_text"].as_str().map(clean)?;
    let damage = if restoration.as_i64() == Some(0) {
        String::new()
    } else {
        format!("Its damage costs {}. ", word(terms, "restoration_text"))
    };
    Some(format!(
        "{damage}{released} of the deposit comes back.{owes}"
    ))
}

/// Turns the soundings of other rigs off or on.
fn quiet(list: &Value) -> DeskLine<'_> {
    let quiet = list["quiet_soundings"].as_bool();
    let label = if quiet == Some(true) {
        "Hear the soundings of other rigs"
    } else {
        "Mute the soundings of other rigs"
    };
    let (gate, turn) = match quiet {
        Some(quiet) => (Gate::Open, if quiet { "off" } else { "on" }),
        None => {
            let why = "The server did not say whether they are off.";
            (Gate::Shut(why.to_owned()), "")
        }
    };
    DeskLine::Row(FeedRow {
        key: "quiet".to_owned(),
        label: label.to_owned(),
        title: "Soundings".to_owned(),
        act: RowAct::Send {
            gate,
            act: label.to_owned(),
            command: format!("+tv/quiet {turn}"),
        },
        detail: Box::new(Vec::new),
    })
}

/// One design that Occator leases.
fn offer<'a>(row: &'a Value, first: Option<&Settles>) -> DeskLine<'a> {
    let unit = word(row, "unit");
    let name = unit.rsplit('.').next().unwrap_or_default();
    let name = name.strip_prefix("tv_").unwrap_or(name).replace('_', " ");
    let price = format!(
        "{} for {} IC days, and {} held as a deposit",
        word(row, "fee_text"),
        word(row, "term_ic_days"),
        word(row, "deposit_text")
    );
    let total = row["fee_minor"]
        .as_i64()
        .zip(row["deposit_minor"].as_i64())
        .filter(|_| row["term_ic_days"].is_i64())
        .map(|(fee, deposit)| {
            let owed = first.map_or(0, |first| first.owed_minor);
            format_minor_credits(fee.saturating_add(deposit).saturating_add(owed))
        });
    // The prospecting rig has no word of its own.
    let is_word = |word: &str| {
        let plain = |b: u8| b.is_ascii_lowercase() || b.is_ascii_digit() || b"_-".contains(&b);
        !word.is_empty() && word.bytes().all(plain)
    };
    let command = match row.get("design") {
        Some(Value::Null) => Some("+tv/lease go".to_owned()),
        Some(Value::String(word)) if is_word(word) => Some(format!("+tv/lease {word} go")),
        _ => None,
    };
    let gate = match Gate::of(row, "can_lease") {
        // Nobody pays what they were not told (Q-53-7).
        Gate::Open if total.is_none() || command.is_none() => {
            Gate::Shut("The server did not say how much it is.".to_owned())
        }
        Gate::Open if first.is_none() => Gate::Shut(UNSETTLED.to_owned()),
        gate => gate,
    };
    let act = match (&gate, total) {
        (Gate::Open, Some(total)) => format!("Lease it for {total}: {price}"),
        _ => "Lease".to_owned(),
    };
    let settles = first.and_then(|first| first.words.clone());
    DeskLine::Row(FeedRow {
        key: format!("lease {unit}"),
        label: format!("{} {price}", column(&name, 14)),
        title: format!("Lease: {name}"),
        act: sends(gate, act, command),
        detail: Box::new(move || settles.iter().cloned().map(Line::raw).collect()),
    })
}
