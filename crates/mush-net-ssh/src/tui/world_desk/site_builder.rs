//! The site builder, from the feed `build` (doc 53 unit CL.61). The twins are the web's `siteBuilder.ts` and
//! Unity's `TacSimSiteBuilder.cs`. **The brief, the questions, the findings and the names in a plan are the
//! words of a player or of a model: they are shown, and make no act.**

use super::super::desk::grouped_rows;
use super::*;

const BUILD: &str = "build";
/// Whose the words are that the plan brings.
const WHOSE_WORDS: &str = "The names in the plan, the findings and the questions are the words of the building \
                           agent, which is a model, or of a player.";

pub(super) fn shows(opened: Option<&str>) -> Vec<PortSections> {
    let one: &'static [&'static str] = &["proposals"];
    let all = PortSections::new(BUILD, &["proposals", "standing", "places"]);
    let opened = opened.map(|id| PortSections {
        params: one_proposal(id),
        ..PortSections::new(BUILD, one)
    });
    std::iter::once(all).chain(opened).collect()
}

/// The request for one proposal whole. The list has only the start of its brief.
fn one_proposal(id: &str) -> Params {
    let id = id.parse::<u64>().ok();
    Params::from_iter([("proposal_id".to_owned(), json!(id))])
}

pub(super) fn lines<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let view = |section: &str| feeds.port.view(BUILD, section, &Params::new());
    let opened = opened.map(str::to_owned);
    let mut lines = section_rows("Your Proposals", view("proposals"), |section| {
        let none = "You have no proposal. Ask for a site below, and the building agent plans it.";
        grouped_rows(section.data(), none, |row| {
            let is_open = opened.is_some() && opened == row["id"].as_u64().map(|id| id.to_string());
            proposal(feeds, row, is_open)
        })
    });
    lines.extend(section_rows(
        "Where You Can Ask for a Site",
        view("places"),
        |section| list_rows(section.data(), "No neighborhood takes sites now.", place),
    ));
    lines.extend(section_rows("Your Standing", view("standing"), |section| {
        standing(section.data())
    }));
    lines
}

/// [`word`], but with `null` as an empty text.
fn said(row: &Value, key: &str) -> String {
    match row.get(key) {
        Some(Value::Null) => String::new(),
        _ => word(row, key),
    }
}

fn is_null(row: &Value, key: &str) -> bool {
    row.get(key).is_some_and(Value::is_null)
}

fn status(row: &Value) -> &'static str {
    match row["status"].as_str() {
        Some("planning") => "Being planned",
        Some("needs_answers") => "Needs answers",
        Some("needs_work") => "Needs work",
        Some("ready") => "Ready to build",
        Some("capped") => "At its cost cap",
        Some("failed") => "Failed",
        Some("applied") => "Built",
        Some("withdrawn") => "Withdrawn",
        _ => UNKNOWN,
    }
}

/// `site.park` as the player types it.
fn kind_word(row: &Value) -> String {
    let kind = said(row, "kind");
    kind.strip_prefix("site.")
        .map(str::to_owned)
        .unwrap_or(kind)
}

/// What was asked for, in the words of whoever asked.
fn asked_for(row: &Value) -> String {
    if let Some(pack) = row.get("from_pack").filter(|pack| !pack.is_null()) {
        let (id, version) = (word(pack, "id"), word(pack, "version"));
        return format!("Asked for: {id}@{version}, made anew");
    }
    let kind = if is_null(row, "kind") {
        String::new()
    } else {
        format!("{} — ", kind_word(row))
    };
    let cut = if row["brief_truncated"] == true {
        "…"
    } else {
        ""
    };
    format!("Asked for: {kind}{}{cut}", said(row, "brief"))
}

// ---- The proposals --------------------------------------------------------------------------------

/// A proposal, and below it what the player can do with it once Enter has opened it.
fn proposal<'a>(feeds: DeskFeeds<'a>, row: &'a Value, is_open: bool) -> Vec<DeskLine<'a>> {
    let id = word(row, "id");
    let whole = is_open.then(|| feeds.port.view(BUILD, "proposals", &one_proposal(&id)));
    let mut lines = vec![DeskLine::Row(FeedRow {
        key: format!("proposal {id}"),
        label: format!(
            "{} {} {}",
            column(&format!("#{id}"), 6),
            column(status(row), 16),
            asked_for(row)
        ),
        title: format!("Proposal #{id} — {}", status(row)),
        act: row["id"].as_u64().map_or(RowAct::Read, |id| RowAct::Open {
            id: id.to_string(),
            what: "the plan, what the check found, and what the building agent asks",
        }),
        detail: Box::new(move || match whole {
            None => prose(&asked_for(row)).collect(),
            Some(view) => {
                section_lines(view, "r", |section| match rows_of(section.data()).next() {
                    Some(named) => detail(named),
                    None => vec![note(&format!("You have no proposal #{}.", word(row, "id")))],
                })
            }
        }),
    })];
    if let Some(SectionView::Data(section)) = whole {
        lines.extend(rows_of(section.data()).take(1).flat_map(acts));
    }
    lines
}

fn detail(row: &Value) -> Vec<Line<'static>> {
    let mut lines: Vec<Line<'static>> = prose(&asked_for(row)).collect();
    if !is_null(row, "status_text") {
        lines.extend(prose(&format!("Why: {}", word(row, "status_text"))));
    }
    let rounds = word(row, "rounds");
    let calls = if rounds == "1" { "call" } else { "calls" };
    let cost = row["cost_usd"].as_f64();
    let cost = cost.map_or_else(|| UNKNOWN.to_owned(), |usd| format!("${usd:.2}"));
    let model = if is_null(row, "model") {
        String::new()
    } else {
        format!(", by {}", word(row, "model"))
    };
    let planned = format!("Planned so far: {rounds} {calls} for {cost}{model}.");
    lines.extend(prose(&planned));
    lines.push(note(WHOSE_WORDS));

    tell(
        &mut lines,
        "The building agent asks",
        row,
        "questions",
        |q| {
            let (number, text) = (word(q, "number"), word(q, "text"));
            format!("{number}. {text} {}", answer(q))
        },
    );
    match row.get("pack") {
        None => lines.push(Line::raw(format!("The plan: {UNKNOWN}"))),
        Some(Value::Null) => lines.push(Line::raw("The plan: There is none yet.")),
        Some(pack) => {
            let title = format!("The plan: {}@{}", word(pack, "id"), word(pack, "version"));
            tell(&mut lines, &title, pack, "entries", |entry| {
                let name = if is_null(entry, "name") {
                    String::new()
                } else {
                    format!(" — {}", word(entry, "name"))
                };
                format!("{} {}{name}", word(entry, "kind"), word(entry, "id"))
            });
        }
    }
    let title = "What it changes of what stands";
    tell(&mut lines, title, row, "changes", |change| {
        ["change", "kind", "id"]
            .map(|key| word(change, key))
            .join(" ")
    });
    let findings = rows_of(&row["findings"]);
    let stops = findings
        .filter(|finding| finding["is_blocking"] == true)
        .count();
    let title = match stops {
        0 => "What the check found".to_owned(),
        1 => "What the check found, of which 1 stops the build".to_owned(),
        _ => format!("What the check found, of which {stops} stop the build"),
    };
    tell(&mut lines, &title, row, "findings", |finding| {
        word(finding, "text")
    });
    let title = "What you told the building agent";
    tell(&mut lines, title, row, "feedback", |text| {
        text.as_str().unwrap_or(UNKNOWN).to_owned()
    });
    lines
}

fn answer(question: &Value) -> String {
    if is_null(question, "answer") {
        "Not answered yet.".to_owned()
    } else {
        format!("Your answer: {}", word(question, "answer"))
    }
}

/// A list under its heading. One that the server left out as `null`, or that is empty, has no heading either.
fn tell(
    lines: &mut Vec<Line<'static>>,
    title: &str,
    row: &Value,
    key: &str,
    words: impl Fn(&Value) -> String,
) {
    if is_null(row, key) {
        return;
    }
    let list = &row[key];
    let mut told: Vec<Line<'static>> = if list["rows"].is_array() {
        let rows = rows_of(list).map(|row| format!("  {}", words(row).replace('\n', " ")));
        rows.flat_map(|line| prose(&line).collect::<Vec<_>>())
            .collect()
    } else {
        vec![note(UNKNOWN_LIST)]
    };
    told.extend(cut_note(list));
    if !told.is_empty() {
        lines.extend(prose(&format!("{title}:")));
        lines.extend(told);
    }
}

/// What the player can do with the opened proposal. Words go through the input box.
fn acts(row: &Value) -> Vec<DeskLine<'_>> {
    let id = row["id"].as_u64();
    let line = |key: String, label: String, act: RowAct, detail: Vec<String>| {
        DeskLine::Row(FeedRow {
            key,
            title: label.clone(),
            label: format!("    {label}"),
            act,
            detail: Box::new(move || detail.iter().flat_map(|line| prose(line)).collect()),
        })
    };
    let mut lines: Vec<DeskLine<'_>> = rows_of(&row["questions"])
        .map(|question| {
            let number = word(question, "number");
            let text = format!("{number}. {}", word(question, "text"));
            let command = id
                .zip(question["number"].as_u64())
                .map(|(id, number)| format!("+build/answer {id}/{number}="));
            line(
                format!("answer {number}"),
                format!("Answer {text}"),
                fill(
                    Gate::of(question, "can_answer"),
                    "Answer it in the input box",
                    command,
                ),
                vec![text, answer(question)],
            )
        })
        .collect();
    lines.push(line(
        "feedback".to_owned(),
        "Send feedback".to_owned(),
        fill(
            Gate::of(row, "can_send_feedback"),
            "Tell the building agent in the input box what to change",
            id.map(|id| format!("+build/feedback {id}=")),
        ),
        Vec::new(),
    ));
    // What staff ask for has no request behind it, and no review before it.
    let (review, request) = if is_null(row, "request_id") {
        ("", "")
    } else {
        (" and waits for its review", ", and the request behind it")
    };
    let number = word(row, "id");
    let build = format!(
        "Build proposal {number}: the site stands at once{review}, and you cannot withdraw it any more"
    );
    let withdraw = format!("Withdraw proposal {number} for good{request}");
    for (verb, label, act) in [
        ("build", "Build it", build),
        ("withdraw", "Withdraw", withdraw),
    ] {
        let command =
            id.map(|id| format!("+build/{} {id}", if verb == "build" { "go" } else { verb }));
        let gate = Gate::of(row, &format!("can_{verb}"));
        let act = isidis::takes(gate, act, command, true);
        lines.push(line(verb.to_owned(), label.to_owned(), act, Vec::new()));
    }
    lines
}

/// Puts the start of a command into the input box.
fn fill(gate: Gate, act: &'static str, line: Option<String>) -> RowAct {
    let gate = match (gate, &line) {
        (Gate::NotOffered, _) => return RowAct::Read,
        (Gate::Open, None) => Gate::Shut(isidis::UNNAMED.to_owned()),
        (gate, _) => gate,
    };
    let line = line.unwrap_or_default();
    RowAct::Fill { gate, act, line }
}

// ---- The places and the standing ------------------------------------------------------------------

/// Another place can have the same name, so the command takes the `id`.
fn place(row: &Value) -> Option<FeedRow<'_>> {
    let name = word(row, "name");
    let here = if row["is_here"] == true {
        " (you are here)"
    } else {
        ""
    };
    let id = row["id"].as_str().map(clean);
    Some(FeedRow {
        key: format!("place {}", word(row, "id")),
        label: format!(
            "{name}{here}: {} of {} sites taken.",
            word(row, "used"),
            word(row, "allowed")
        ),
        title: name,
        act: fill(
            Gate::of(row, "can_place"),
            "Ask for a site here in the input box",
            id.map(|id| format!("+build/place shop {id}=")),
        ),
        detail: Box::new(|| {
            vec![Line::raw(
                "Put the kind that you want in place of \"shop\", in one word, such as park or house, and \
                 describe the site after the \"=\".",
            )]
        }),
    })
}

/// How much the player may still ask for, and what became of each request.
fn standing(held: &Value) -> Vec<DeskLine<'_>> {
    let none = if held["cap"] == 0 {
        " You can ask for nothing until staff set your cap anew."
    } else {
        ""
    };
    let summary = format!(
        "Requests: {} of {} in use. Strikes: {}.{none}",
        word(held, "used"),
        word(held, "cap"),
        word(held, "strikes")
    );
    let mut lines = vec![DeskLine::Note(note(&summary))];
    lines.extend(list_rows(
        &held["requests"],
        "You have asked for nothing yet.",
        request,
    ));
    lines
}

fn request(row: &Value) -> Option<FeedRow<'_>> {
    let place = if is_null(row, "place") {
        "a place that is gone".to_owned()
    } else {
        word(row, "place")
    };
    let ticket = (!is_null(row, "ticket_id")).then(|| word(row, "ticket_id"));
    let in_ticket = ticket
        .as_ref()
        .map_or_else(String::new, |id| format!(" (ticket #{id})"));
    let because = if is_null(row, "reason") {
        String::new()
    } else {
        format!(": {}", word(row, "reason"))
    };
    let state = match row["state"].as_str() {
        Some("generating") => "being planned".to_owned(),
        Some("proposed") => format!("planned, in proposal #{}", word(row, "proposal_id")),
        Some("activated") => format!("built, and waits for its review{in_ticket}"),
        Some("needs_changes") => {
            format!("built, and the reviewer wants something changed{in_ticket}")
        }
        Some("approved") => "built and approved".to_owned(),
        Some("withdrawn") => format!("withdrawn{because}"),
        Some("struck") => format!("struck by staff{because}"),
        _ => UNKNOWN.to_owned(),
    };
    let label = format!("{} in {place}: {state}", kind_word(row));
    let mut detail = vec![label.clone()];
    detail.extend(ticket.map(|id| {
        format!("The words of the reviewer are in ticket #{id}, on the tab \"Compliance\".")
    }));
    Some(FeedRow {
        key: format!("request {}", word(row, "id")),
        label,
        title: format!("Your request in {place}"),
        act: RowAct::Read,
        detail: Box::new(move || detail.iter().flat_map(|line| prose(line)).collect()),
    })
}
