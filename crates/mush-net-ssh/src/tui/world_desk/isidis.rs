//! The Isidis operation, from `isidis_operation` of `port.network` (doc 53 unit CL.60). The twins are the
//! web's `isidisOperation.ts` and Unity's `TacSimIsidisOperation.cs`.

use super::super::desk::grouped_rows;
use super::super::port_feeds::Section;
use super::super::rig_doing::ic_rate;
use super::*;

pub(super) const SECTION: &str = "isidis_operation";
const IC_DAY: i64 = 86_400;
/// The server moves an operation on once a minute, so the answer is new one minute after the time.
const MOVED_ON_SECS: i64 = 60;

/// Nobody agrees to what they were not told (Q-53-7).
const UNPRICED: &str = "The server did not say all of its terms.";
pub(super) const UNNAMED: &str = "The server did not say which one it is.";

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = network(feeds, SECTION);
    section_rows("Isidis Concession Operation", view, |section| {
        let now = ic_now(section, feeds.now);
        let held = section.data();
        let mut lines = vec![
            operation(held, now, ic_rate(section.frame())),
            concession(held, now),
        ];
        lines.extend(work(held));
        lines.extend(past(held, now));
        lines
    })
}

/// The last time of the operation that has passed since the answer was made: no hint tells of it.
pub(super) fn ran_out(feeds: DeskFeeds<'_>) -> Option<i64> {
    let SectionView::Data(section) = network(feeds, SECTION) else {
        return None;
    };
    let (operation, header) = (&section.data()["operation"], section.frame());
    let (now_ic, read) = (header["now_ic"].as_i64()?, header["now_utc"].as_i64()?);
    ["opens_ic", "closes_ic"]
        .iter()
        .filter_map(|key| operation[*key].as_i64())
        .filter(|at| *at > now_ic)
        .map(|at| {
            let left = at.saturating_sub(now_ic).div_euclid(ic_rate(header));
            read.saturating_add(left).saturating_add(MOVED_ON_SECS)
        })
        .filter(|at| *at <= feeds.now)
        .max()
}

/// The IC clock at `now`, in Unix seconds.
fn ic_now(section: &Section, now: i64) -> Option<i64> {
    let header = section.frame();
    let then = header["now_ic"].as_i64()?;
    let since = header["now_utc"].as_i64();
    let since = since.map_or(0, |read| now.saturating_sub(read).max(0));
    Some(then.saturating_add(since.saturating_mul(ic_rate(header))))
}

/// `3d ago (IC)`.
fn ago(row: &Value, key: &str, now: Option<i64>) -> String {
    match row[key].as_i64().zip(now) {
        Some((at, now)) => format!("{} ago (IC)", span_words(now.saturating_sub(at))),
        None => format!("at an {UNKNOWN} time"),
    }
}

/// When a moment of the IC clock comes, by that clock and by the player's own.
fn ahead(row: &Value, key: &str, now: Option<i64>, rate: i64) -> String {
    let Some((at, now)) = row[key].as_i64().zip(now) else {
        return format!("at an {UNKNOWN} time");
    };
    let left = at.saturating_sub(now);
    if left <= 0 {
        return "now".to_owned();
    }
    let real = match left / rate / 3_600 {
        0 => "less than one real hour".to_owned(),
        1 => "about 1 real hour".to_owned(),
        hours => format!("about {hours} real hours"),
    };
    format!("in {} (IC), {real}", span_words(left))
}

fn side(row: &Value) -> &'static str {
    match row["side"].as_str() {
        Some("republic") => "the Republic",
        Some("freeport") => "the Freeport",
        _ => UNKNOWN,
    }
}

fn result(row: &Value) -> &'static str {
    match row["outcome"].as_str() {
        Some("republic") => "the Republic won, and assumed the Concession's administration",
        Some("freeport") => "the Freeport held the Concession",
        Some("none") => "it ended with no change at Isidis",
        _ => "the result is unknown",
    }
}

/// `a`, `a and b`, `a, b and c`.
fn in_words(names: &[String]) -> String {
    match names {
        [] => UNKNOWN.to_owned(),
        [one] => one.clone(),
        [head @ .., last] => format!("{} and {last}", head.join(", ")),
    }
}

fn read_row<'a>(key: &str, label: String, title: String, detail: Vec<String>) -> DeskLine<'a> {
    DeskLine::Row(FeedRow {
        key: key.to_owned(),
        label,
        title,
        act: RowAct::Read,
        detail: Box::new(move || detail.iter().flat_map(|line| prose(line)).collect()),
    })
}

/// Whose operation it is, when, and what is at stake. **Only one in its notice or its window goes on:** a
/// decided one stays here for months.
fn operation<'a>(held: &Value, now: Option<i64>, rate: i64) -> DeskLine<'a> {
    let op = match held.get("operation") {
        Some(Value::Null) => {
            let title = "No operation is declared at Isidis".to_owned();
            let next = "When the Concession Review fills, the Republic declares one.";
            return read_row("operation", title.clone(), title, vec![next.to_owned()]);
        }
        Some(op) => op,
        None => {
            let title = format!("Operation {UNKNOWN}");
            return read_row("operation", title.clone(), title, Vec::new());
        }
    };
    let (phase, when) = match op["phase"].as_str() {
        Some("notice") => {
            let (opens, closes) = (
                ahead(op, "opens_ic", now, rate),
                ahead(op, "closes_ic", now, rate),
            );
            let when = format!("The window opens {opens}, and closes {closes}.");
            ("Notice", when)
        }
        Some("open") => {
            let closes = ahead(op, "closes_ic", now, rate);
            ("Open", format!("The window is open. It closes {closes}."))
        }
        Some("settling") => (
            "Settling",
            "The window is closed, and the result is not settled yet.".to_owned(),
        ),
        Some("decided") => ("Decided", format!("Decided: {}.", result(op))),
        _ => (UNKNOWN, format!("Where it stands: {UNKNOWN}")),
    };
    let declared = match op.get("declared_ic") {
        Some(Value::Null) => String::new(),
        _ => format!("Declared {}. ", ago(op, "declared_ic", now)),
    };
    let defenders = op["defenders"].as_array().into_iter().flatten();
    let defenders: Vec<String> = defenders.map(|who| word(who, "name")).collect();
    let title = format!("Operation #{}", word(op, "id"));
    let detail = vec![
        format!("{declared}{when}"),
        format!(
            "{}, for the Republic, against {}, for the Freeport, defending.",
            word(&op["declarer"], "name"),
            in_words(&defenders)
        ),
        format!("The stake: {}", word(held, "stake_text")),
    ];
    read_row("operation", format!("{title} — {phase}"), title, detail)
}

/// Who holds the Concession, what decides the operation, and the clocks of the two sides.
fn concession<'a>(held: &Value, now: Option<i64>) -> DeskLine<'a> {
    let holder = match held.get("holder") {
        None => format!("Isidis now: {UNKNOWN}"),
        Some(Value::Null) => "Isidis now: nobody administers the Concession.".to_owned(),
        Some(holder) => {
            let long = match (holder.get("since_ic"), now) {
                (Some(Value::Null), _) => String::new(),
                (Some(since), Some(now)) if since.is_i64() => {
                    let since = now.saturating_sub(since.as_i64().unwrap_or(now));
                    format!(", for {} (IC)", span_words(since))
                }
                _ => format!(", since an {UNKNOWN} time"),
            };
            let (who, terms) = (side(holder), word(holder, "terms_text"));
            format!("Isidis now: {who} administers the Concession{long}. {terms}")
        }
    };
    let farm = &held["tank_farm"];
    let (good, target) = (word(farm, "good_label"), word(farm, "target_t"));
    let mut rule = format!(
        "How it is decided: the Freeport holds if Occator's tank farm at Isidis has at least {target} t of \
         {good} when the window closes."
    );
    let level = match farm.get("level_t") {
        Some(Value::Null) => {
            rule.push_str(" It has not been read yet.");
            "not read yet".to_owned()
        }
        _ => {
            let level = word(farm, "level_t");
            let days = farm["read_ic_day"].as_i64().zip(now);
            let days = days.map(|(read, now)| now.div_euclid(IC_DAY).saturating_sub(read).max(0));
            let since = match days {
                None => format!("on an {UNKNOWN} day"),
                Some(0) => "today (IC)".to_owned(),
                Some(1) => "1 IC day ago".to_owned(),
                Some(days) => format!("{days} IC days ago"),
            };
            rule.push_str(&format!(
                " The last reading is {level} t, first read {since}."
            ));
            level
        }
    };
    let mut detail = vec![holder, rule];
    match held["clocks"].as_array() {
        None => detail.push(format!("The clocks: {UNKNOWN}")),
        Some(clocks) => detail.extend(clocks.iter().map(|clock| {
            let (filled, all) = (word(clock, "filled"), word(clock, "segments"));
            let counts = clock["filled"].as_i64().zip(clock["segments"].as_i64());
            let full = if counts.is_some_and(|(filled, all)| filled >= all) {
                ", filled"
            } else {
                ""
            };
            let title = word(clock, "title");
            format!("{title} ({}): {filled} of {all}{full}.", side(clock))
        })),
    }
    let label = format!("The Concession: Occator Tank Farm ({good}) {level} / {target} t");
    read_row("concession", label, "The Concession".to_owned(), detail)
}

fn past<'a>(held: &Value, now: Option<i64>) -> Option<DeskLine<'a>> {
    let past = held.get("past");
    let rows = past.and_then(|past| past["rows"].as_array());
    let detail: Vec<String> = match rows {
        None => vec![UNKNOWN_LIST.to_owned()],
        Some(rows) if rows.is_empty() => return None,
        Some(rows) => rows
            .iter()
            .map(|row| {
                let (id, declared) = (word(row, "id"), ago(row, "declared_ic", now));
                format!("Operation #{id}, declared {declared}: {}.", result(row))
            })
            .collect(),
    };
    let title = "Past Operations".to_owned();
    Some(read_row("past", title.clone(), title, detail))
}

// ---- The work for it ------------------------------------------------------------------------------

/// The jobs and the bid, while the operation goes on.
fn work(held: &Value) -> Vec<DeskLine<'_>> {
    let over = match held.get("operation") {
        Some(op) => op.is_null() || matches!(op["phase"].as_str(), Some("settling" | "decided")),
        None => false,
    };
    if over {
        return Vec::new();
    }
    let bid = held.get("bid").filter(|bid| !bid.is_null());
    let mut lines = vec![DeskLine::Heading("Work for It".into())];
    let jobs = &held["work"];
    let bare =
        jobs["rows"].as_array().is_some_and(Vec::is_empty) && jobs["record_unreadable"] != true;
    if bid.is_none() || !bare {
        lines.extend(grouped_rows(jobs, "No job is posted for it now.", job));
    }
    match bid {
        Some(bid) => lines.push(bid_row(bid)),
        None if held.get("bid").is_none() => lines.push(DeskLine::Note(note(&format!(
            "The Republic's bid: {UNKNOWN}"
        )))),
        None => {}
    }
    lines
}

/// `command` goes out on the second press, and only when the player reads every figure that they agree to.
pub(super) fn takes(gate: Gate, act: String, command: Option<String>, complete: bool) -> RowAct {
    let (gate, command) = match (gate, command) {
        (Gate::NotOffered, _) => return RowAct::Read,
        (Gate::Open, None) => (Gate::Shut(UNNAMED.to_owned()), String::new()),
        (Gate::Open, Some(_)) if !complete => (Gate::Shut(UNPRICED.to_owned()), String::new()),
        (gate, command) => (gate, command.unwrap_or_default()),
    };
    RowAct::Send {
        gate,
        act,
        command,
        terms: String::new(),
    }
}

fn number(text: Option<&str>) -> Option<&str> {
    text.filter(|n| !n.is_empty() && n.bytes().all(|b| b.is_ascii_digit()))
}

fn job(row: &Value) -> Vec<DeskLine<'_>> {
    let (id, pay, port) = (
        word(row, "job"),
        word(row, "pay_text"),
        word(row, "port_name"),
    );
    let term = &row["term"];
    let secs = term["term_ic_secs"].as_i64();
    let secs = secs.filter(|_| term["kind"] == "from_acceptance");
    let within = secs.map_or_else(
        || format!("term: {UNKNOWN}"),
        |secs| format!("within {} (IC) of taking it", span_words(secs)),
    );
    let bond = match row.get("bond_text") {
        Some(Value::Null) => "no bond".to_owned(),
        _ => format!("a bond of {}", word(row, "bond_text")),
    };
    let complete = row["pay_text"].is_string() && row.get("bond_text").is_some() && secs.is_some();
    let names = |what: &str| format!("Take {what} for {pay}, with {bond}, to be done {within}");
    let place = |way: &Value, end: &str| word(&way[end], "port_name");
    let job = number(row["job"].as_str());
    let gate = Gate::of(row, "can_take");
    let line = |key: String, title: String, detail: String, act: RowAct| {
        DeskLine::Row(FeedRow {
            key,
            label: format!("{} {} {detail}", column(&title, 30), column(&pay, 12)),
            title,
            act,
            detail: Box::new(move || prose(&detail).collect()),
        })
    };
    if row["kind"] == "haul" {
        let haul = &row["haul"];
        let title = format!("Haul #{id}");
        let detail = format!(
            "Carry {} t of {} from {} to {}, with {bond}, {within}. Take it at {port}.",
            word(haul, "qty"),
            word(haul, "good_label"),
            place(haul, "from"),
            place(haul, "to"),
        );
        let command = job.map(|job| format!("+haul/accept {job} go"));
        let act = takes(gate, names(&format!("haul #{id}")), command, complete);
        return vec![line(format!("haul {id}"), title, detail, act)];
    }
    let escort = &row["escort"];
    let whom = match escort.get("hull_name") {
        Some(Value::Null) => "whoever takes the haul".to_owned(),
        _ => word(escort, "hull_name"),
    };
    let detail = format!(
        "Guard {whom} on the passage from {} to {}, with {bond}, {within}. It is posted at {port}.",
        place(&escort["journey"], "from"),
        place(&escort["journey"], "to"),
    );
    let ships = escort["with"].as_array().map_or(&[][..], Vec::as_slice);
    if gate != Gate::Open || ships.is_empty() {
        let act = takes(gate, format!("Take escort #{id}"), None, complete);
        return vec![line(
            format!("escort {id}"),
            format!("Escort #{id}"),
            detail,
            act,
        )];
    }
    ships
        .iter()
        .map(|ship| {
            let name = word(ship, "hull_name");
            let hull = ship["hull_id"].as_str();
            let hull = number(hull.and_then(|hull| hull.strip_prefix('#')));
            let command = job
                .zip(hull)
                .map(|(job, hull)| format!("+escort/accept {job} with=#{hull} go"));
            let what = format!("escort #{id} with {name}");
            let act = takes(Gate::of(ship, "can_take"), names(&what), command, complete);
            line(
                format!("escort {id} {}", word(ship, "hull_id")),
                format!("Escort #{id} with {name}"),
                detail.clone(),
                act,
            )
        })
        .collect()
}

/// What the Republic buys so that it does not reach Isidis.
fn bid_row(bid: &Value) -> DeskLine<'_> {
    let (id, good) = (word(bid, "listing_id"), word(bid, "good_label"));
    let price = format!("{} a tonne", word(bid, "unit_price_text"));
    let most = format!("{} t", word(bid, "remaining"));
    let detail = format!(
        "{} buys up to {most} of {good}. Sell into it at {}.",
        word(&bid["buyer"], "name"),
        word(bid, "port_name")
    );
    let complete = bid["unit_price_text"].is_string() && bid["remaining"].is_u64();
    let command = bid["listing_id"].as_u64();
    let act = takes(
        Gate::of(bid, "can_sell"),
        format!(
            "Sell all the {good} that you hold there into the bid, {most} at most, for {price}"
        ),
        command.map(|id| format!("+market/sell {id}=all")),
        complete,
    );
    let title = format!("The Republic's bid #{id}");
    DeskLine::Row(FeedRow {
        key: format!("bid {id}"),
        label: format!("{} {price}  {detail}", column(&title, 30)),
        title,
        act,
        detail: Box::new(move || prose(&detail).collect()),
    })
}
