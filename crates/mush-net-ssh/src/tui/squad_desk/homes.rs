//! The homes that the player lives in and the places that let them in, from `home` (doc 53 unit CL.56). A guest
//! goes by their number, which finds them wherever they are.

use super::parties::{fill, name, number};
use super::*;

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = |section| feeds.port.view(HOME, section, &Params::new());
    let mut lines = section_rows("Your Homes", view("homes"), |section| {
        grouped_rows(section.data(), "You have no home.", home)
    });
    lines.extend(section_rows("Guest Access", view("guest_of"), |section| {
        let empty = "You have no standing invitation.";
        list_rows(section.data(), empty, |place| {
            let property = word(place, "property");
            Some(FeedRow {
                key: format!("guest of {property}"),
                label: format!("{property}: you are a guest here."),
                title: property,
                act: RowAct::Read,
                detail: Box::new(Vec::new),
            })
        })
    }));
    lines
}

fn home(row: &Value) -> Vec<DeskLine<'_>> {
    let id = word(row, "tenancy_id");
    let title = format!("{} (#{id})", word(row, "property"));
    let said = |status: &str, detail: Vec<String>| {
        DeskLine::Row(FeedRow {
            key: format!("home {id}"),
            label: format!("{title} [{status}]"),
            title: title.clone(),
            act: RowAct::Read,
            detail: Box::new(move || detail.iter().cloned().map(Line::raw).collect()),
        })
    };
    if row["is_under_review"] == true {
        let review = "Staff have to repair the records of this home. Until then only they get in, and no \
                      rent is taken.";
        return vec![said("under review", vec![review.to_owned()])];
    }
    let status = word(row, "status").replace('_', " ");
    let mut lines = vec![said(&status, about(row))];
    let of = row["tenancy_id"].as_u64();
    for who in row["guests"].as_array().into_iter().flatten() {
        let person = name(Some(who));
        let command = of
            .zip(number(who))
            .map(|(home, who)| format!("+guest remove {who} home=#{home}"));
        lines.push(act_row(
            format!("guest {id} {}", word(who, "id")),
            format!("guest: {person}"),
            sends(Gate::Open, format!("Send {person} away"), command),
            Vec::new(),
        ));
    }
    let admit = fill(
        Gate::of(row, "can_admit_guest"),
        "Name them in the input box",
        of.map(|home| format!("+guest add home=#{home} ")),
    );
    let label = format!("Admit a guest to {title}");
    lines.push(act_row(format!("admit {id}"), label, admit, Vec::new()));
    // Nobody gives up what they were not told of (Q-53-7). The act stays short enough for the last line.
    let (gate, act) = match row["leaving_ends_it_for_all"].as_bool() {
        Some(true) => (
            Gate::Open,
            "Move out for good and end the home for everybody",
        ),
        Some(false) => (Gate::Open, "Move out for good"),
        None => {
            let why = "The server did not say whether it ends the home for everybody.";
            (Gate::Shut(why.to_owned()), "Move out for good")
        }
    };
    let command = of.map(|home| format!("+home/leave #{home}"));
    lines.push(act_row(
        format!("move out {id}"),
        format!("Move out of {title}"),
        sends(gate, act.to_owned(), command),
        Vec::new(),
    ));
    lines
}

/// What `+home` says of a home.
fn about(row: &Value) -> Vec<String> {
    let tenants = row["tenants"].as_array().map(|all| {
        let names: Vec<String> = all.iter().map(|who| name(Some(who))).collect();
        names.join(", ")
    });
    let guests = row["guests"].as_array();
    let guests = guests.map(|all| format!("{} of {}", all.len(), word(row, "max_guests")));
    let unknown = || UNKNOWN.to_owned();
    let mut lines = vec![
        format!("Tenants: {}", tenants.unwrap_or_else(unknown)),
        format!("Funding: {}", funding(&row["funding"])),
    ];
    match row.get("inspection") {
        None => lines.push(format!("Inspection: {UNKNOWN}")),
        Some(Value::Null) => {}
        Some(term) => {
            let who = match term["who"].get("name") {
                Some(Value::Null) => "somebody who is gone".to_owned(),
                _ => word(&term["who"], "name"),
            };
            let when = word(term, "when").replace('_', " ");
            lines.push(format!("Inspection: {who} ({when})"));
        }
    }
    match row["is_with_staff"].as_bool() {
        Some(true) => lines
            .push("Staff were asked to decide. Nothing else will happen on its own.".to_owned()),
        Some(false) => {}
        None => lines.push(format!("Whether staff were asked to decide: {UNKNOWN}")),
    }
    lines.push(format!("Guests: {}", guests.unwrap_or_else(unknown)));
    lines
}

/// Who carries the home. The amount and the date of a rent are in `port.finance`.
fn funding(funding: &Value) -> String {
    let number = |key: &str| match funding.get(key) {
        Some(Value::Null) => "none yet".to_owned(),
        _ => format!("#{}", word(funding, key)),
    };
    match funding["kind"].as_str() {
        Some("exact") => format!(
            "exact, contract {}, rent obligation {}",
            number("contract_id"),
            number("obligation_id")
        ),
        Some("abstract") => format!("abstract, {}", word(funding, "standing")),
        _ => UNKNOWN.to_owned(),
    }
}
