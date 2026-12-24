//! The void that is on offer, the fields that hold a party of the player's, and those that are open, from
//! `port.operations` (doc 53 unit CL.38a).

use super::super::port_feeds::SectionView;
use super::*;

/// Inside a field the server refuses both.
const IN_FIELD: &str =
    "This opens a field, and you are in one: mark a party of it, and fire from your cockpit.";
const FIELD_UNKNOWN: &str = "It is not known whether you are in a field, and this opens one.";
/// On the marks of the parties while their list is not the last word.
const FIELD_OLD: &str = "This list may be out of date, and the letters go with the field.";

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = feeds.void_offer.map_or_else(Vec::new, void);
    let fields = feeds.port.view(OPERATIONS, "active_fields", &Params::new());
    lines.extend(section_rows("Your Fields", fields, |section| {
        let empty = "No field holds a party of yours.";
        grouped_rows(section.data(), empty, |row| field(row, section.old))
    }));
    lines.extend(contact_rows(fields));
    let open = feeds.port.view(OPERATIONS, "open_fields", &Params::new());
    lines.extend(section_rows("Open Fields", open, |section| {
        grouped_rows(section.data(), "No field is open anywhere.", |row| {
            let field = format!(
                "{} (field #{})",
                word(row, "port_name"),
                word(row, "ordinal")
            );
            vec![DeskLine::Note(Line::raw(field))]
        })
    }));
    lines
}

fn void(offer: &Value) -> Vec<DeskLine<'_>> {
    let count = word(offer, "change_count");
    let changes = if count == "1" { "change" } else { "changes" };
    let mut said = vec![format!(
        "Your party fired on a friend. A void cancels {count} {changes} of standing. Yours:"
    )];
    match offer["changes"].as_array() {
        None => said.push(UNKNOWN.to_owned()),
        Some(all) => said.extend(all.iter().map(change)),
    }
    said.push("Your next command ends this offer, whatever it is.".to_owned());
    let label = "Void the friendly fire".to_owned();
    let act = sends(
        Gate::of(offer, "can_void"),
        label.clone(),
        Some("+field/void".to_owned()),
    );
    vec![
        DeskLine::Heading("Friendly Fire".into()),
        act_row("void".to_owned(), label, act, said),
    ]
}

fn change(change: &Value) -> String {
    let effect = |effect: &Value| {
        let faction = match effect.get("faction_name") {
            Some(Value::Null) => "a faction that hides itself".to_owned(),
            _ => word(effect, "faction_name"),
        };
        let delta = effect["delta"].as_i64();
        let delta = delta.map_or_else(|| UNKNOWN.to_owned(), |delta| format!("{delta:+}"));
        format!("{faction} {delta}")
    };
    let effects = change["effects"].as_array();
    let effects = effects.map_or_else(
        || UNKNOWN.to_owned(),
        |all| all.iter().map(effect).collect::<Vec<_>>().join(", "),
    );
    format!(
        "Field #{} on {}, party {}: {effects}",
        word(change, "ordinal"),
        word(change, "port_name"),
        word(change, "party")
    )
}

fn field(row: &Value, old: bool) -> Vec<DeskLine<'_>> {
    let title = format!("Field #{}", word(row, "ordinal"));
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("field {}", word(row, "site")),
        label: format!(
            "{title} is open on {}: your party is {}; {} parties are on the ground.",
            word(row, "port_name"),
            word(row, "party"),
            word(row, "party_count")
        ),
        title,
        act: RowAct::Read,
        detail: Box::new(move || {
            let units = row["party_units"].as_array();
            units.map_or_else(
                || vec![Line::raw(format!("Units of your party: {UNKNOWN}"))],
                |units| units.iter().map(unit).map(Line::raw).collect(),
            )
        }),
    })];
    let nobody = |line: &str| DeskLine::Note(note(&format!("  {line}")));
    match row.get("parties") {
        None => lines.push(nobody(&format!("The other parties: {UNKNOWN}"))),
        Some(Value::Null) => lines.push(nobody("The leader of your party marks the others.")),
        Some(parties) => {
            let others = parties.as_array().into_iter().flatten();
            let others: Vec<_> = others.filter(|party| party["is_own"] != true).collect();
            if others.is_empty() {
                lines.push(nobody("No other party is on the ground."));
            }
            lines.extend(others.into_iter().map(|party| mark(party, row, old)));
        }
    }
    lines
}

fn unit(row: &Value) -> String {
    let mut notes = Vec::new();
    if row["is_pilot"] == true {
        notes.push("you fly it".to_owned());
    }
    if row["is_aboard"] == true {
        notes.push("you are aboard".to_owned());
    }
    match row["arrived"].as_bool() {
        Some(true) => {}
        Some(false) => notes.push("still on the way".to_owned()),
        None => notes.push(format!("arrived: {UNKNOWN}")),
    }
    let name = word(row, "unit_name");
    if notes.is_empty() {
        name
    } else {
        format!("{name} ({})", notes.join(", "))
    }
}

/// Another party of the field, for the leader of the player's own.
fn mark<'a>(party: &Value, field: &Value, old: bool) -> DeskLine<'a> {
    let site = word(field, "site");
    let letter = word(party, "party");
    let mark = match party.get("mark") {
        Some(Value::Null) => "no mark".to_owned(),
        _ => word(party, "mark"),
    };
    // With this, a cleared mark is hostile again.
    let stance = if party["is_hostile_by_stance"] == true {
        ", which an organization of yours declared"
    } else {
        ""
    };
    let line = mark_party(field, &letter);
    let gate = match Gate::of(party, "can_mark") {
        Gate::Open if old => Gate::Shut(FIELD_OLD.to_owned()),
        Gate::Open if line.is_none() => {
            Gate::Shut("The server did not say which one it is.".to_owned())
        }
        gate => gate,
    };
    let act = match gate {
        Gate::NotOffered => RowAct::Read,
        gate => RowAct::Fill {
            gate,
            act: "Mark it in the input box: hostile, friendly or clear",
            line: line.unwrap_or_default(),
        },
    };
    act_row(
        format!("mark {site} {letter}"),
        format!("Party {letter}: {mark}{stance}"),
        act,
        Vec::new(),
    )
}

/// The start of the mark on a party. It names the field, because the line can wait in the box until the player
/// stands in another one, or in none.
fn mark_party(field: &Value, letter: &str) -> Option<String> {
    let site = field["site"].as_str()?;
    let ordinal = field["ordinal"].as_u64()?;
    let is_id = |b: u8| b.is_ascii_lowercase() || b.is_ascii_digit() || b == b'_' || b == b'.';
    let is_letter = letter.len() == 1 && letter.bytes().all(|b| b.is_ascii_uppercase());
    (is_letter && !site.is_empty() && site.bytes().all(is_id))
        .then(|| format!("+field/mark {site}#{ordinal}/{letter}="))
}

/// The commands on a contact outside a field. Both open one.
fn contact_rows(fields: &SectionView) -> [DeskLine<'_>; 2] {
    let rows = match fields {
        SectionView::Data(section) if !section.old => section.data()["rows"]
            .as_array()
            .map(|rows| (rows.len(), section.data()["record_unreadable"] == true)),
        _ => None,
    };
    let gate = match rows {
        Some((0, false)) => Gate::Open,
        Some((1.., _)) => Gate::Shut(IN_FIELD.to_owned()),
        _ => Gate::Shut(FIELD_UNKNOWN.to_owned()),
    };
    [
        (
            "Mark a contact hostile (<bearing> [<band>]=hostile)",
            "mark bearing",
        ),
        ("Open fire on a contact (<bearing> [<band>])", "fire"),
    ]
    .map(|(label, verb)| {
        DeskLine::Row(FeedRow {
            key: format!("{verb} a contact"),
            label: label.to_owned(),
            title: "A contact on the ground".to_owned(),
            act: RowAct::Fill {
                gate: gate.clone(),
                act: "Give its bearing in the input box",
                line: format!("+field/{verb} "),
            },
            detail: Box::new(|| {
                let costs = "It opens a field, and fire on a friend costs faction standing.";
                vec![note(costs)]
            }),
        })
    })
}
