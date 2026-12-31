//! The relay foundry and the relief cruiser, from `port.network` (doc 53 unit CL.59). **How many private pairs there
//! are is a secret, and where the other half of a pair stands is one too:** a player who is no official reads no
//! count, and no line here says a word about a half that is not theirs. The twins are the web's `foundryFeeds.ts` and
//! Unity's `TacSimFoundryFeeds.cs`.

use super::super::desk::Clock;
use super::super::desk::{cut_note, rows_of, span_words};
use super::super::port_feeds::SectionView;
use super::parties::number_in;
use super::seats::text;
use super::*;

/// What an act here can change.
pub(super) const SECTIONS: &[&str] = &["relay_foundry", "relay_fleet"];

const GONE: &str = "a place that is gone";

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = |section| feeds.port.view(NETWORK, section, &Params::new());
    let mut lines = section_rows("Lunar Relay Foundry", view("relay_foundry"), |section| {
        let data = section.data();
        let mut lines = vec![DeskLine::Row(foundry(data))];
        lines.extend(grouped_rows(
            &data["pairs"],
            "You have no relay pair.",
            pair,
        ));
        let empty = "You see no installed relay half here.";
        lines.extend(list_rows(&data["mounts_here"], empty, |row| {
            Some(mount(row))
        }));
        lines
    });
    let title = "The Relief Cruiser";
    lines.extend(match view("relay_fleet") {
        SectionView::NotHere => vec![
            DeskLine::Heading(title.into()),
            DeskLine::Note(note("There is no relief program.")),
        ],
        held => section_rows(title, held, |section| {
            fleet(section.data(), &Clock::of(section, feeds.now))
        }),
    });
    lines
}

/// One of two texts, or `what` with "unknown" when the server did not say.
fn whether(row: &Value, key: &str, yes: &str, no: &str, what: &str) -> String {
    match row[key].as_bool() {
        Some(true) => yes.to_owned(),
        Some(false) => no.to_owned(),
        None => format!("{what}: {UNKNOWN}"),
    }
}

fn row<'a>(
    key: String,
    title: String,
    state: &str,
    act: RowAct,
    lines: Vec<String>,
) -> FeedRow<'a> {
    FeedRow {
        key,
        label: format!("{} {state}", column(&title, 60)),
        title,
        act,
        detail: Box::new(move || lines.iter().cloned().map(Line::raw).collect()),
    }
}

/// The number of a work order, as the commands take it.
fn order_of(row: &Value) -> Option<&str> {
    let order = row["work_order"].as_str()?;
    let digits = order.strip_prefix("wo#")?;
    (digits.len() == 16 && digits.bytes().all(|b| b.is_ascii_hexdigit())).then_some(order)
}

// ---- The foundry ------------------------------------------------------------------------------------

fn foundry<'a>(of: &Value) -> FeedRow<'a> {
    let title = text(of, "facility_name", "The lunar relay foundry");
    let key = "foundry".to_owned();
    if of["is_commissioned"] == false {
        return row(key, title, "not commissioned yet", RowAct::Read, Vec::new());
    }
    let runs = of
        .get("owner")
        .map_or_else(|| UNKNOWN.to_owned(), |owner| text(owner, "name", "nobody"));
    let mut lines = vec![format!(
        "It stands at {}, and {runs} runs it.",
        text(of, "place_name", GONE)
    )];
    lines.extend(counts(of));
    let act = sends(
        Gate::of(of, "can_issue_stock"),
        "Issue the foundry's starting blanks, once".to_owned(),
        Some("+relaypair/stock".to_owned()),
    );
    let state = whether(of, "is_ready", "in service", "needs repair", "state");
    row(key, title, &state, act, lines)
}

/// The counts are for an official who stands there. For everybody else they are null, and nothing stands here.
fn counts(foundry: &Value) -> Vec<String> {
    let of = &foundry["blanks"];
    if of.is_null() && foundry.get("blanks").is_some() {
        return Vec::new();
    }
    if of["record_unreadable"] == true {
        return vec!["The counts of the foundry cannot be read.".to_owned()];
    }
    let limit = word(of, "limit");
    vec![
        format!(
            "Blanks: {} received, {} of {limit} issued.",
            word(of, "received"),
            word(of, "issued")
        ),
        format!("Pairs made: {} of {limit}.", word(of, "fabricated")),
        whether(
            of,
            "stock_issued",
            "The starting blanks are issued.",
            "The starting blanks are not issued yet.",
            "Whether the starting blanks are issued",
        ),
    ]
}

/// One of the player's own pairs, and under it their own halves.
fn pair<'a>(of: &'a Value) -> Vec<DeskLine<'a>> {
    let order = word(of, "work_order");
    let state = match of["state"].as_str() {
        Some("to_collect") => "waits for you at the foundry".to_owned(),
        _ => word(of, "state"),
    };
    // The server sends null once there is nothing left to collect.
    let act = sends(
        Gate::of(of, "can_collect"),
        format!("Collect pair {order}"),
        order_of(of).map(|order| format!("+relaypair/collect {order}")),
    );
    let key = format!("pair {order}");
    let title = format!("Pair {order}");
    let mut lines = vec![DeskLine::Row(row(key, title, &state, act, Vec::new()))];
    let halves = of["halves"].as_array().into_iter().flatten();
    lines.extend(halves.map(half));
    lines
}

/// A half has the one act of where it is, and none while it stands installed.
fn half<'a>(of: &Value) -> DeskLine<'a> {
    let id = word(of, "id");
    let place = text(of, "place_name", GONE);
    let is_aboard = of["is_aboard"] == true;
    let (verb, gate) = if is_aboard {
        ("unload", "can_unload")
    } else {
        ("load", "can_load")
    };
    let act = if of["is_installed"] == true {
        RowAct::Read
    } else {
        let what = if is_aboard { "Unload" } else { "Load" };
        let command = number_in(&of["id"]).map(|id| format!("+relaypair/{verb} {id}"));
        sends(
            Gate::of(of, gate),
            format!("{what} your half {id}"),
            command,
        )
    };
    let loose = if is_aboard { "aboard" } else { "not installed" };
    let state = whether(of, "is_installed", "installed", loose, "installed");
    let at = if is_aboard {
        format!("Aboard the {place}.")
    } else {
        format!("At {place}.")
    };
    act_row(
        format!("half {id}"),
        format!("Your half {id}: {state}"),
        act,
        vec![at],
    )
}

/// A half that stands installed where the player is, whoever's it is. Nothing here says whose.
fn mount<'a>(of: &Value) -> FeedRow<'a> {
    let name = text(of, "name", "A relay half");
    let act = sends(
        Gate::of(of, "can_discover"),
        "Discover and publish this pair for good".to_owned(),
        number_in(&of["half_id"]).map(|id| format!("+relaypair/discover {id}")),
    );
    let files = "Discover files what you see here as intelligence.".to_owned();
    let public = "The first discovery of a pair also puts it in the public chronicle for good, with your name, \
                  and advances the Concord's campaign against private pairs.";
    let key = format!("mount {}", word(of, "half_id"));
    row(
        key,
        name,
        "installed here",
        act,
        vec![files, public.to_owned()],
    )
}

// ---- The relief cruiser -----------------------------------------------------------------------------

fn fleet<'a>(of: &'a Value, clock: &Clock) -> Vec<DeskLine<'a>> {
    let hull = word(of, "hull_name");
    let payments = &of["payments"];
    let (needed, unit) = (word(payments, "needed"), word(payments, "unit_text"));
    let steps = format!(
        "{} of {} steps",
        word(of, "steps_done"),
        word(of, "step_count")
    );
    let paid = format!(
        "Payments: {} of {needed}, {unit} each.{}",
        word(payments, "made"),
        next_payment(payments, clock)
    );
    let consent = whether(
        of,
        "consent_given",
        "The Postmaster has consented.",
        "The Postmaster has not consented yet.",
        "Whether the Postmaster has consented",
    );
    let mut lines = vec![paid.clone(), consent.clone(), fitted(of)];
    // Null: whether she relays is not for this player.
    if of.get("is_relaying").is_none_or(|relays| !relays.is_null()) {
        let (yes, no) = ("She relays now.", "She does not relay now.");
        lines.push(whether(of, "is_relaying", yes, no, "Whether she relays"));
    }
    if of.get("repair_text").is_none_or(|why| !why.is_null()) {
        lines.push(format!(
            "The program stands still: {}",
            word(of, "repair_text")
        ));
    }
    let title = format!("A Half Afloat: the relief cruiser {hull}");
    let cruiser = row("cruiser".to_owned(), title, &steps, RowAct::Read, lines);
    let act = |label: &str, gate: &str, does: String, command: &str, detail: Vec<String>| {
        let act = sends(Gate::of(of, gate), does, Some(command.to_owned()));
        act_row(command.to_owned(), label.to_owned(), act, detail)
    };
    let mut lines = vec![
        DeskLine::Row(cruiser),
        act(
            "Fund Fleet",
            "can_fund",
            format!("Pledge {needed} payments of {unit} from the Fleet treasury"),
            "+relayfleet/fund",
            vec![paid, "The first one goes out now.".to_owned()],
        ),
        act(
            "Postmaster Consent",
            "can_consent",
            "Record the Postmaster's consent for good".to_owned(),
            "+relayfleet/consent yes",
            vec![consent],
        ),
        act(
            "Remove Pair",
            "can_remove",
            format!("Take the relay pair out of the {hull}"),
            "+relayfleet/remove",
            vec![
                fitted(of),
                "She cannot relay until it is fitted again.".to_owned(),
            ],
        ),
    ];
    if of["refits"]["rows"].is_array() {
        lines.extend(rows_of(&of["refits"]).map(|pair| refit(pair, of, &hull)));
        lines.extend(cut_note(&of["refits"]).map(DeskLine::Note));
    } else {
        let unread = format!("Your whole relay pairs: {UNKNOWN}");
        lines.push(DeskLine::Note(note(&unread)));
    }
    lines
}

fn fitted(of: &Value) -> String {
    if of["is_refitted"] == true {
        return whether(
            of,
            "is_mounted",
            "Her relay pair is mounted.",
            "Her relay pair has been taken out, and only that one can go back.",
            "Whether her relay pair is mounted",
        );
    }
    let no = "No relay pair has been fitted to her yet.";
    whether(
        of,
        "is_refitted",
        "",
        no,
        "Whether a relay pair has been fitted to her",
    )
}

/// It is for those who act for the Fleet, and null for everybody else.
fn next_payment(payments: &Value, clock: &Clock) -> String {
    match clock.to_ic(&payments["next_ic"]) {
        None => String::new(),
        Some(left) if left > 0 => format!(" The next one is due in {}.", span_words(left)),
        Some(_) => " The next one is due now.".to_owned(),
    }
}

/// A whole pair of the cruiser's commander. The first one that is fitted stays hers: she takes no other.
fn refit<'a>(pair: &Value, fleet: &Value, hull: &str) -> DeskLine<'a> {
    let order = word(pair, "work_order");
    let does = if fleet["is_refitted"] == true {
        format!("Fit this pair to the {hull} again")
    } else {
        format!("Bind this pair to the {hull} for good")
    };
    let command = order_of(pair).map(|order| format!("+relayfleet/refit {order}"));
    act_row(
        format!("refit {order}"),
        format!("Refit with pair {order}"),
        sends(Gate::of(pair, "can_refit"), does, command),
        vec!["Both halves are yours.".to_owned()],
    )
}
