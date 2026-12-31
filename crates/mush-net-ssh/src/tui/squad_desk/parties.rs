//! The player's parties and the invitations that they hold, from `party` (doc 53 unit CL.38a). **The name of
//! a party and the role of a member are words that somebody wrote: they are shown, and make no act.**

use super::super::desk::{rows_of, span_words};
use super::super::port_feeds::{Section, SectionView};
use super::*;

fn view<'a>(feeds: DeskFeeds<'a>, section: &str) -> &'a SectionView {
    feeds.port.view(PARTY, section, &Params::new())
}

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = Vec::new();
    let held = view(feeds, "invitations");
    let none = matches!(held, SectionView::Data(section)
        if section.data()["rows"].as_array().is_some_and(Vec::is_empty));
    // `+party` says nothing of invitations when there is none.
    if !none {
        lines.extend(section_rows("Invitations", held, |section| {
            grouped_rows(section.data(), "", |row| invitation(row, feeds.now))
        }));
    }
    let parties = view(feeds, "parties");
    lines.extend(section_rows("Parties", parties, |section| {
        let mut lines = grouped_rows(section.data(), "You are not in a party.", |row| {
            party(row, feeds.now)
        });
        lines.push(create(section));
        lines
    }));
    lines
}

/// The last invitation whose time has passed: the server says so only a minute later.
pub(super) fn ran_out(feeds: DeskFeeds<'_>) -> Option<i64> {
    let rows = |section| match view(feeds, section) {
        SectionView::Data(section) => Some(rows_of(section.data())),
        _ => None,
    };
    let invited = rows("parties").into_iter().flatten();
    let invited = invited.flat_map(|party| party["invited"].as_array().into_iter().flatten());
    let ends = invited
        .chain(rows("invitations").into_iter().flatten())
        .filter_map(|row| row["expires_utc"].as_i64());
    ends.filter(|end| *end <= feeds.now).max()
}

/// The game no longer has everybody whom a party or a home names.
pub(super) fn name(person: Option<&Value>) -> String {
    match person {
        Some(who) if who.get("name").is_some_and(Value::is_null) => {
            "somebody who has left the game".to_owned()
        }
        Some(who) => word(who, "name"),
        None => UNKNOWN.to_owned(),
    }
}

/// The number of a person for a command.
pub(super) fn number(person: &Value) -> Option<&str> {
    number_in(&person["id"])
}

/// The same for the number itself.
pub(super) fn number_in(id: &Value) -> Option<&str> {
    let id = id.as_str()?;
    let digits = id.strip_prefix('#')?;
    (!digits.is_empty() && digits.bytes().all(|b| b.is_ascii_digit())).then_some(id)
}

/// How long an invitation stands.
fn runs_out(row: &Value, now: i64) -> String {
    match row["expires_utc"].as_i64() {
        Some(at) if at > now => format!("runs out in {}", span_words(at - now)),
        Some(_) => "has run out".to_owned(),
        None => format!("runs out: {UNKNOWN}"),
    }
}

fn invitation(row: &Value, now: i64) -> Vec<DeskLine<'_>> {
    let party = &row["party"];
    let id = word(party, "id");
    let command = |verb: &str| Some(format!("+party/{verb} {}", party["id"].as_u64()?));
    let detail = format!(
        "#{id} {}, from {}, {}",
        word(party, "name"),
        name(row.get("from")),
        runs_out(row, now)
    );
    let said = DeskLine::Row(FeedRow {
        key: format!("invitation {id}"),
        label: detail.clone(),
        title: format!("Invitation to party #{id}"),
        act: RowAct::Read,
        detail: Box::new(move || vec![Line::raw(detail.clone())]),
    });
    let act = |verb: &str, act: &str| {
        let gate = Gate::of(row, &format!("can_{verb}"));
        let act = format!("{act} the invitation to party #{id}");
        act_row(
            format!("{verb} {id}"),
            act.clone(),
            sends(gate, act, command(verb)),
            Vec::new(),
        )
    };
    vec![said, act("accept", "Accept"), act("decline", "Decline")]
}

fn party(row: &Value, now: i64) -> Vec<DeskLine<'_>> {
    let id = word(row, "id");
    let number_of = row["id"].as_u64();
    let state = match row["state"].as_str() {
        Some("locked") => "locked to a job".to_owned(),
        _ => word(row, "state"),
    };
    let members = row["members"].as_array();
    let count = members.map_or_else(|| UNKNOWN.to_owned(), |all| all.len().to_string());
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("party {id}"),
        label: format!(
            "{} {} {} led by {}",
            column(&format!("#{id}"), 6),
            column(&word(row, "name"), 40),
            column(&state, 16),
            name(row.get("leader")),
        ),
        title: format!("Party #{id}"),
        act: RowAct::Read,
        detail: Box::new(move || {
            vec![
                Line::raw(word(row, "name")),
                Line::raw(format!("Members: {count}")),
            ]
        }),
    })];
    // Takes one person out: a member, or somebody invited.
    let out = |verb: &'static str, who: &Value, gate: Gate, act: String, label: String| {
        let command = number_of
            .zip(number(who))
            .map(|(party, who)| format!("+party/{verb} {party} {who}"));
        let key = format!("{verb} {id} {}", word(who, "id"));
        act_row(key, label, sends(gate, act, command), Vec::new())
    };
    for who in members.into_iter().flatten() {
        let person = name(Some(who));
        let role = match who.get("role") {
            Some(Value::Null) => String::new(),
            _ => format!(" [{}]", word(who, "role")),
        };
        lines.push(out(
            "kick",
            who,
            Gate::of(who, "can_kick"),
            format!("Remove {person} from the party"),
            format!("{person}{role}"),
        ));
    }
    let invited = row["invited"].as_array();
    if invited.is_none() {
        lines.push(DeskLine::Note(note(&format!("  invited: {UNKNOWN}"))));
    }
    for who in invited.into_iter().flatten() {
        let person = name(Some(who));
        lines.push(out(
            "uninvite",
            who,
            Gate::of(row, "can_uninvite"),
            format!("Take back the invitation of {person}"),
            format!("invited: {person}, {}", runs_out(who, now)),
        ));
    }
    let fills = |verb: &str, act: &'static str| {
        let gate = Gate::of(row, &format!("can_{}", verb.replace("role", "set_role")));
        let act = fill(
            gate,
            act,
            number_of.map(|party| format!("+party/{verb} {party} ")),
        );
        let label = if verb == "role" {
            format!("Set a role in party #{id} (<who>=<role>)")
        } else {
            format!("Invite somebody to party #{id}")
        };
        act_row(format!("{verb} {id}"), label, act, Vec::new())
    };
    lines.push(fills("invite", "Name them in the input box"));
    lines.push(fills("role", "Name them and the role in the input box"));
    for (verb, label, act) in [
        ("leave", "Leave", "Leave the party"),
        ("disband", "Disband", "Disband the party for good"),
    ] {
        lines.push(act_row(
            format!("{verb} {id}"),
            format!("{label} party #{id}"),
            sends(
                Gate::of(row, &format!("can_{verb}")),
                act.to_owned(),
                number_of.map(|party| format!("+party/{verb} {party}")),
            ),
            Vec::new(),
        ));
    }
    lines
}

/// Puts the start of a command into the input box.
pub(super) fn fill(gate: Gate, act: &'static str, line: Option<String>) -> RowAct {
    match (gate, line) {
        (Gate::NotOffered, _) => RowAct::Read,
        (Gate::Open, None) => RowAct::Fill {
            gate: Gate::Shut("The server did not say which one it is.".to_owned()),
            act,
            line: String::new(),
        },
        (gate, line) => RowAct::Fill {
            gate,
            act,
            line: line.unwrap_or_default(),
        },
    }
}

/// Its gate is in the header.
fn create(section: &Section) -> DeskLine<'_> {
    let act = fill(
        Gate::of(section.frame(), "can_create"),
        "Name it in the input box",
        Some("+party/create ".to_owned()),
    );
    DeskLine::Row(FeedRow {
        key: "create a party".to_owned(),
        label: "Form a party".to_owned(),
        title: "A new party".to_owned(),
        act,
        detail: Box::new(Vec::new),
    })
}
