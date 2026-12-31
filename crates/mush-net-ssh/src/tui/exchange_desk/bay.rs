//! **The bay** (doc 53 unit CL.35): what `bay` of `port.industry` says of a hull, and what the player may
//! have done to her, as `docs/interface/08-panel-feeds.md` describes it. The twins are `bayDesk.ts` on the
//! web and Unity's `TacSimBayDesk`. All three make the same rows with the same words, and
//! `web/src/lib/fixtures/bay_desk_words.json` holds them to that. The server decides what is true, what an
//! act costs and whether the player may.
//!
//! The terminal orders one job or all of them. An order for some takes `+bay/order` in the box.

use super::super::desk::UNKNOWN_LIST;
use super::*;

pub(in crate::tui) const INDUSTRY_FEED: &str = "port.industry";
const NOT_SAID_HOW_MUCH: &str = "The server did not say how much it is.";
const AT_RISK: &str = "At your risk: the claim on her is open, and a failed claim repays nothing.";

/// The parameters that ask for the whole row of one hull. The list has it only for its first.
fn of_hull(hull_id: &str) -> Params {
    Params::from_iter([("hull_id".to_owned(), Value::from(hull_id))])
}

pub(super) fn shows(opened: Option<&str>) -> Vec<PortSections> {
    let list = PortSections::new(INDUSTRY_FEED, &["bay"]);
    let hull = opened.map(|hull| PortSections {
        params: of_hull(hull),
        ..PortSections::new(INDUSTRY_FEED, &["bay"])
    });
    std::iter::once(list).chain(hull).collect()
}

pub(super) fn lines<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let list = feeds.port.view(INDUSTRY_FEED, "bay", &Params::new());
    let view = opened.map_or(list, |hull| {
        feeds.port.view(INDUSTRY_FEED, "bay", &of_hull(hull))
    });
    let title = match view {
        SectionView::Data(section) => rows_of(section.data()).next().map(hull_title),
        _ => None,
    };
    let title = title.map_or_else(|| "Ship Bay".to_owned(), |hull| format!("Ship Bay: {hull}"));
    let mut lines = match list {
        SectionView::Data(section) => hulls(section.data()),
        _ => Vec::new(),
    };
    lines.extend(section_rows(title, view, |section| {
        let Some(row) = rows_of(section.data()).next() else {
            return vec![DeskLine::Note(note(
                if !section.data()["rows"].is_array() {
                    UNKNOWN_LIST
                } else if opened.is_some() {
                    "The bay tells you nothing of that hull."
                } else {
                    "No ship and no rig of yours is here."
                },
            ))];
        };
        let groups = bay_desk(row).into_iter();
        groups
            .flat_map(|group| draw(group.title.to_owned(), group.lines))
            .collect()
    }));
    lines
}

/// The hulls of the list, when there is more than one. Enter asks for the whole row of one.
fn hulls(list: &Value) -> Vec<DeskLine<'_>> {
    let cut = cut_note(list).map(DeskLine::Note);
    if rows_of(list).nth(1).is_none() && cut.is_none() {
        return Vec::new();
    }
    let rows = rows_of(list).map(|row| {
        let id = word(row, "hull_id");
        DeskLine::Row(FeedRow {
            key: format!("hull {id}"),
            label: format!("{}: {}", hull_title(row), condition(row)),
            title: hull_title(row),
            act: RowAct::Open {
                id,
                what: "Show her bay",
            },
            detail: Box::new(Vec::new),
        })
    });
    std::iter::once(DeskLine::Heading("Hulls in the bays".into()))
        .chain(rows)
        .chain(cut)
        .collect()
}

/// What Enter does on a line, on the second press.
pub(super) struct BayAct {
    /// What it does and what it costs.
    pub names: String,
    pub command: String,
    pub gate: Gate,
}

pub(super) struct BayLine {
    pub text: String,
    pub act: Option<BayAct>,
}

struct BayGroup {
    title: &'static str,
    lines: Vec<BayLine>,
}

/// The lines of one group under its title. The works and the cores have groups like these.
pub(super) fn draw<'a>(title: String, lines: Vec<BayLine>) -> Vec<DeskLine<'a>> {
    let lines = lines.into_iter().map(|BayLine { text, act }| {
        let Some(BayAct {
            names,
            command,
            gate,
        }) = act
        else {
            return DeskLine::Note(Line::raw(text));
        };
        DeskLine::Row(FeedRow {
            key: command.clone(),
            label: text.clone(),
            title: title.clone(),
            // Only a page is not sent from here: the player says the rest of it.
            act: if command.starts_with("page ") {
                RowAct::Fill {
                    gate,
                    act: "Write the page",
                    line: command,
                }
            } else {
                RowAct::Told {
                    gate,
                    act: names,
                    command,
                }
            },
            detail: Box::new(move || vec![Line::raw(text.clone())]),
        })
    });
    let lines: Vec<DeskLine<'a>> = lines.collect();
    std::iter::once(DeskLine::Heading(title.into()))
        .chain(lines)
        .collect()
}

// ---- Words ---------------------------------------------------------------------------------------

pub(super) fn line(text: impl Into<String>) -> BayLine {
    BayLine {
        text: text.into(),
        act: None,
    }
}

pub(super) fn act_line(text: String, act: BayAct) -> BayLine {
    let act = Some(act).filter(|act| act.gate != Gate::NotOffered);
    BayLine { text, act }
}

/// A field in words, with `none` for null and for an empty text.
pub(super) fn said(row: &Value, key: &str, none: &str) -> String {
    match row.get(key) {
        Some(Value::Null) => none.to_owned(),
        Some(Value::String(text)) if text.is_empty() => none.to_owned(),
        Some(Value::Bool(_) | Value::Array(_) | Value::Object(_)) => UNKNOWN.to_owned(),
        _ => word(row, key),
    }
}

pub(super) fn is_null(row: &Value, key: &str) -> bool {
    row.get(key).is_some_and(Value::is_null)
}

pub(super) fn list_of(list: &Value) -> Option<&Vec<Value>> {
    list.as_array().or_else(|| list["rows"].as_array())
}

/// `4h00`, as `+bay` prints a time of the IC clock.
fn hours(row: &Value, key: &str) -> String {
    row[key].as_i64().map_or_else(
        || UNKNOWN.to_owned(),
        |secs| {
            let minutes = secs.max(0) / 60;
            format!("{}h{:02}", minutes / 60, minutes % 60)
        },
    )
}

fn time_of(job: &Value) -> String {
    hours(job, "duration_ic_secs")
}

/// `1 IC day`, `12 IC days`: a number of whole units of the IC clock.
pub(super) fn ic_time(count: Option<i64>, unit: &str) -> String {
    match count {
        Some(1) => format!("1 IC {unit}"),
        Some(count) => format!("{count} IC {unit}s"),
        None => format!("{UNKNOWN} IC {unit}s"),
    }
}

fn kilos(bale: &Value) -> String {
    let (alloys, fittings) = (said(bale, "alloys_kg", ""), said(bale, "fittings_kg", ""));
    format!("{alloys} kg of alloys and {fittings} kg of fittings")
}

fn is_away(row: &Value) -> bool {
    row["facility"]["away"] == true
}

/// An amount in words. Away from port nobody is paid, and there the server sends null.
pub(super) fn price(row: &Value, key: &str, away: bool) -> String {
    let minor = format!("{key}_minor");
    if away && is_null(row, &minor) {
        "no fee".to_owned()
    } else if row[&minor].is_number() {
        said(row, &format!("{key}_text"), "")
    } else {
        UNKNOWN.to_owned()
    }
}

/// An open gate for an act without a price shuts: the player would pay what they did not see.
pub(super) fn priced(gate: Gate, cost: &str) -> Gate {
    if gate == Gate::Open && cost == UNKNOWN {
        Gate::Shut(NOT_SAID_HOW_MUCH.to_owned())
    } else {
        gate
    }
}

/// What an act does, with its figures. An act that is off has none: its reason stands in their place.
pub(super) fn deed(does: &str, figures: &str, gate: &Gate) -> String {
    let figures = if *gate == Gate::Open { figures } else { "" };
    format!("{does}{figures}")
}

// ---- The desk ------------------------------------------------------------------------------------

/// The desk of `row`, which is the whole row of a hull.
fn bay_desk(row: &Value) -> Vec<BayGroup> {
    let mut groups = vec![
        state(row),
        last_order(row),
        work(row),
        sections(row),
        parts(row),
        magazines(row),
        place(row),
    ];
    groups.retain(|group| !group.lines.is_empty());
    groups
}

/// `Salt Moth (#3)`
fn hull_title(row: &Value) -> String {
    format!(
        "{} ({})",
        said(row, "hull_name", ""),
        said(row, "hull_id", "")
    )
}

/// Her condition, as every row of the list has it. The condition alone does not tell of a jam or lost armor.
fn condition(row: &Value) -> String {
    let repair = match row["needs_repair"].as_bool() {
        Some(true) => "needs repair",
        Some(false) => "needs no repair",
        None => "whether she needs repair is unknown",
    };
    format!("{}, {repair}", said(row, "condition", UNKNOWN))
}

fn state(row: &Value) -> BayGroup {
    let mut lines = vec![line(format!("Condition: {}.", condition(row)))];
    lines.push(line(match row.get("facility") {
        None => "Where she would be worked on is unknown.".to_owned(),
        Some(Value::Null) => said(
            row,
            "facility_blocked_text",
            "Where she would be worked on is not told to you.",
        ),
        Some(facility) => {
            let rate = if is_away(row) {
                " away from port, where her crew does the work for no fee".to_owned()
            } else {
                let rate = facility["multiplier_permille"].as_i64();
                rate.map_or_else(String::new, |permille| {
                    let times = times(permille);
                    format!(", where labor is at {times} times the base rate")
                })
            };
            format!("She stands in a {}{rate}.", said(facility, "class", ""))
        }
    }));
    if row["berthed"].is_object() {
        let workshop = said(&row["berthed"], "workshop_name", "");
        lines.push(line(format!("Berthed in {workshop}.")));
    }
    lines.push(line(match row.get("right") {
        None => "Your right over her is unknown.".to_owned(),
        Some(Value::Null) => "You hold no right to have this hull worked on.".to_owned(),
        Some(right) => format!("Your right: {}.", said(right, "text", "")),
    }));
    if row["right"]["kind"] == "salvor" {
        lines.push(line(AT_RISK));
    }
    if row["held_for"].is_object() {
        let owner = said(&row["held_for"], "name", "");
        lines.push(line(format!("She is held for {owner}.")));
    }
    if row["under_sale"] == true {
        lines.push(line("She is up for sale."));
    }
    if row["scrapped_ic"].is_number() {
        lines.push(line("Scrapped: an irrecoverable shell."));
    }
    if row["settling"] == true {
        lines.push(line("The bay's stores are still settling her last work."));
    }
    if row["record_unreadable"] == true {
        lines.push(line("Her bay record cannot be read."));
    }
    if row["bale"].is_object() {
        lines.push(line(format!("Her bale: {}.", kilos(&row["bale"]))));
    }
    BayGroup {
        title: "Her state",
        lines,
    }
}

/// `1.25` of 1250 thousandths.
fn times(permille: i64) -> String {
    let text = format!("{}.{:03}", permille / 1_000, permille % 1_000);
    text.trim_end_matches('0').trim_end_matches('.').to_owned()
}

fn last_order(row: &Value) -> BayGroup {
    let title = "Her last order";
    let order = match row.get("last_order") {
        None => {
            let lines = vec![line("Her last order is unknown.")];
            return BayGroup { title, lines };
        }
        Some(Value::Null) => {
            let lines = Vec::new();
            return BayGroup { title, lines };
        }
        Some(order) => order,
    };
    let seq = said(order, "seq", "");
    let status = order["status"].as_str();
    let words = match status {
        Some("open") if order["paused_remaining_ic_secs"].is_number() => format!(
            "waiting under a field with {} left",
            hours(order, "paused_remaining_ic_secs")
        ),
        Some("open") => format!(
            "open, done in {} IC time",
            hours(order, "remaining_ic_secs")
        ),
        Some("canceled") => format!("canceled ({})", said(order, "note", "no reason recorded")),
        _ => said(order, "status", ""),
    };
    // An order away from port files no fee.
    let fee = if order["fee_minor"].as_i64() == Some(0) {
        "no fee".to_owned()
    } else {
        price(order, "fee", false)
    };
    let does: Vec<String> = order["jobs"]
        .as_array()
        .into_iter()
        .flatten()
        .map(|job| said(job, "text", ""))
        .collect();
    let does = if does.is_empty() {
        String::new()
    } else {
        format!(" The work: {}.", does.join(", "))
    };
    let facility = said(order, "facility_class", "");
    let text = format!("Order {seq} in a {facility} for {fee}: {words}.{does}");
    // Without an open order there is nothing to cancel, and the reason would only say so.
    let open = status == Some("open") || order.get("status").is_none();
    let line = if open {
        let gate = Gate::of(row, "can_cancel");
        // Others than the one who booked it may cancel it, and the fee is not theirs.
        let back = match fee.as_str() {
            "no fee" => String::new(),
            UNKNOWN => "; its fee, which is unknown, goes back to whoever paid it".to_owned(),
            fee => format!("; its fee, {fee}, goes back to whoever paid it"),
        };
        let cancel = BayAct {
            names: deed(&format!("Cancel order {seq}"), &back, &gate),
            command: format!("+bay/cancel {}", said(row, "hull_id", "")),
            gate,
        };
        act_line(text, cancel)
    } else {
        line(text)
    };
    BayGroup {
        title,
        lines: vec![line],
    }
}

/// What a job costs: its labor, and beside it the part or the rounds from the workshop's stores.
fn job_price(job: &Value, away: bool) -> String {
    // Her crew cannot do it, and no workshop has said what it asks.
    if away && job["needs_facility"] == "workshop" {
        return "only in a workshop".to_owned();
    }
    let labor = price(job, "cost", away);
    if job["part_minor"].as_i64() == Some(0) || (away && is_null(job, "part_minor")) {
        return labor;
    }
    let part = price(job, "part", false);
    if labor == UNKNOWN || part == UNKNOWN {
        return UNKNOWN.to_owned();
    }
    let what = if is_replace(job) {
        "the part"
    } else {
        "the rounds"
    };
    format!("{labor} and {part} for {what}")
}

fn is_replace(job: &Value) -> bool {
    job["job"]["kind"] == "replace"
}

fn work(row: &Value) -> BayGroup {
    let title = "Work";
    let only = |text: String| BayGroup {
        title,
        lines: vec![line(text)],
    };
    if is_null(row, "quote") {
        let why = "What her work costs is not told to you.";
        return only(said(row, "order_blocked_text", why));
    }
    let quote = &row["quote"];
    let Some(jobs) = list_of(&quote["jobs"]) else {
        return only("What her work costs is unknown.".to_owned());
    };
    if jobs.is_empty() {
        return only("Nothing needs doing.".to_owned());
    }
    let (hull, away) = (said(row, "hull_id", ""), is_away(row));
    let mut lines = Vec::new();
    for job in jobs {
        let (text, time) = (said(job, "text", ""), time_of(job));
        // No price of the rounds means that there are too few of them, and then the gate says so.
        let cost = job_price(job, away);
        let gate = priced(Gate::of(job, "can_order"), &cost);
        let figures = format!(" for {cost}, in {time} IC time");
        let order = BayAct {
            names: deed(&format!("Order {text}"), &figures, &gate),
            command: format!("+bay/order {hull}={}", said(job, "selector", "")),
            gate,
        };
        lines.push(act_line(format!("{text}: {cost}, {time}"), order));
        lines.extend(fits(job, &hull, away));
    }
    match quote.get("total") {
        None => lines.push(line("What all the work costs is unknown.")),
        Some(total) if total.is_object() => lines.extend(all_of_it(quote, total, &hull, away)),
        Some(_) => {}
    }
    BayGroup { title, lines }
}

/// The order for all that this place can do, and what it takes.
fn all_of_it(quote: &Value, total: &Value, hull: &str, away: bool) -> Vec<BayLine> {
    let (fee, time) = (price(total, "fee", away), time_of(total));
    let gate = priced(Gate::of(total, "can_order"), &fee);
    let figures = format!(" for {fee}, in {time} IC time");
    let order = BayAct {
        names: deed("Order all the work", &figures, &gate),
        command: format!("+bay/order {hull}=all"),
        gate,
    };
    let mut lines = vec![act_line(format!("All the work: {fee}, {time}"), order)];
    match list_of(&quote["draws"]) {
        None => lines.push(line("What all the work takes from the hold is unknown.")),
        Some(draws) => lines.extend(draws.iter().map(|draw| {
            let from = match draw["source"].as_str() {
                Some("hold") => "the hold".to_owned(),
                Some("stores") => "the workshop's stores".to_owned(),
                _ => said(draw, "source", ""),
            };
            let (units, good) = (said(draw, "units", ""), said(draw, "good_label", ""));
            line(format!("It takes {units} of {good} from {from}."))
        })),
    }
    if quote["bale_after"].is_object() {
        let left = kilos(&quote["bale_after"]);
        lines.push(line(format!("Her bale after it: {left}.")));
    }
    if quote["berth_cost_minor"].is_number() {
        let cost = said(quote, "berth_cost_text", "");
        lines.push(line(format!("The berth itself costs the workshop {cost}.")));
    }
    lines
}

/// The loose parts in the hold that go into the slot of a `replace`.
fn fits(job: &Value, hull: &str, away: bool) -> Vec<BayLine> {
    if is_null(job, "fits") {
        return Vec::new();
    }
    let Some(rows) = list_of(&job["fits"]) else {
        let unknown = line("Which parts in the hold fit it is unknown.");
        return is_replace(job).then_some(unknown).into_iter().collect();
    };
    let cost = price(job, "cost", away);
    let rows = rows.iter().map(|fit| {
        // Its own time: away from port the job has a workshop's.
        let figures = format!(" for {cost}, in {} IC time", time_of(fit));
        let selector = said(fit, "selector", "");
        let gate = priced(Gate::of(fit, "can_fit"), &cost);
        let text = format!(
            "From the hold: {selector}, {}",
            said(fit, "condition", UNKNOWN)
        );
        let fit = BayAct {
            names: deed(&format!("Fit {selector} from the hold"), &figures, &gate),
            command: format!("+bay/fit {hull}={selector}"),
            gate,
        };
        act_line(text, fit)
    });
    let cut = cut_note(&job["fits"]).map(|cut| line(cut.to_string()));
    rows.chain(cut).collect()
}

fn sections(row: &Value) -> BayGroup {
    let lines = list_of(&row["sections"]).map(|rows| {
        let rows = rows.iter().map(|section| {
            line(format!(
                "{}: {}, {}/{} points",
                said(section, "section", ""),
                said(section, "condition", ""),
                said(section, "points", ""),
                said(section, "points_max", ""),
            ))
        });
        rows.collect()
    });
    BayGroup {
        title: "Sections",
        lines: lines.unwrap_or_else(|| vec![line("Her sections are unknown.")]),
    }
}

fn parts(row: &Value) -> BayGroup {
    let hull = said(row, "hull_id", "");
    let lines = list_of(&row["components"]).map(|rows| {
        let rows = rows.iter().map(|part| {
            let name = said(part, "component", "");
            let loaded = if is_null(part, "rounds_max") {
                String::new()
            } else {
                let (has, most) = (said(part, "rounds", ""), said(part, "rounds_max", ""));
                format!(", {has}/{most} rounds")
            };
            let stocked = &part["part"];
            let fresh = if stocked.is_object() {
                let (good, price) = (
                    said(stocked, "good_label", ""),
                    said(stocked, "price_text", ""),
                );
                format!(". A new one is {good}, {price}")
            } else {
                String::new()
            };
            let text = format!(
                "{name} on {}: {}{loaded}{fresh}",
                said(part, "section", ""),
                said(part, "condition", UNKNOWN)
            );
            let strip = BayAct {
                names: format!("Take {name} off her into the hold"),
                command: format!("+bay/strip {hull}={name}"),
                gate: Gate::of(part, "can_strip"),
            };
            act_line(text, strip)
        });
        rows.collect()
    });
    BayGroup {
        title: "Parts",
        lines: lines.unwrap_or_else(|| vec![line("Her parts are unknown.")]),
    }
}

fn magazines(row: &Value) -> BayGroup {
    let title = "Magazines";
    // Null for one who is told nothing of them.
    if is_null(row, "magazines") {
        let lines = Vec::new();
        return BayGroup { title, lines };
    }
    let lines = list_of(&row["magazines"]).map(|rows| {
        let rows = rows.iter().map(|magazine| {
            // Null when no good of the market loads it.
            let good = if is_null(magazine, "good_label") {
                "rounds".to_owned()
            } else {
                format!("rounds, loaded with {}", said(magazine, "good_label", ""))
            };
            line(format!(
                "{}: {}/{} {good}",
                said(magazine, "mount", ""),
                said(magazine, "rounds", ""),
                said(magazine, "rounds_max", ""),
            ))
        });
        rows.collect()
    });
    BayGroup {
        title,
        lines: lines.unwrap_or_else(|| vec![line("Her magazines are unknown.")]),
    }
}

/// Taking her out of a bay and putting her back, and what the workshop buys.
fn place(row: &Value) -> BayGroup {
    let hull = said(row, "hull_id", "");
    let mut lines = vec![act_line(
        "Her berth: a workshop takes her out of her carrier's bay".to_owned(),
        BayAct {
            names: "Berth her in the workshop".to_owned(),
            command: format!("+bay/berth {hull}"),
            gate: Gate::of(row, "can_berth"),
        },
    )];
    if row.get("stow_targets").is_none() {
        lines.push(line("Which carriers can take her is unknown."));
    }
    let targets = list_of(&row["stow_targets"]).into_iter().flatten();
    lines.extend(targets.map(|target| {
        let carrier = hull_title(target);
        let stow = BayAct {
            names: format!("Stow her in {carrier}"),
            command: format!("+bay/stow {hull}={}", said(target, "hull_id", "")),
            gate: Gate::of(target, "can_stow"),
        };
        act_line(format!("A carrier for her: {carrier}"), stow)
    }));
    let bale = &row["bale_return"];
    if !is_null(row, "bale_return") {
        let does = "Sell what is left of her bale";
        let command = format!("+bay/return {hull}");
        lines.push(sale(bale, "can_return", "Her bale", does, command));
    }
    if !is_null(row, "scrap") {
        let does = "Break her up for good";
        let command = format!("+bay/scrap {hull}");
        lines.push(sale(&row["scrap"], "can_scrap", "Her hull", does, command));
    }
    // Every line here but one is an act. One that is not for the player is not told of.
    lines.retain(|line| line.act.is_some() || line.text.starts_with("Which"));
    BayGroup {
        title: "Berth and scrap",
        lines,
    }
}

/// `offer` is null in no row that comes here. One that is not there has no gate, and that is unknown.
fn sale(offer: &Value, gate: &str, what: &str, does: &str, command: String) -> BayLine {
    let credit = price(offer, "credit", false);
    let gate = priced(Gate::of(offer, gate), &credit);
    // It is null while the workshop does not take her.
    let pays = if is_null(offer, "credit_minor") {
        "nothing now"
    } else {
        &credit
    };
    let text = format!("{what}: the workshop pays {pays}");
    let names = deed(does, &format!(", and get {credit}"), &gate);
    act_line(
        text,
        BayAct {
            names,
            command,
            gate,
        },
    )
}

#[cfg(test)]
mod tests;
