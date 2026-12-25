//! The player's journey, the checkpoints and what they hold, from `atlas.travel` (doc 53 unit CL.57a). **An
//! order to wait says nothing of the other:** whether they travel, how far they are, or why the order ended is
//! in no line here. The twins are the web's `travelFeeds.ts` and Unity's `TacSimTravelFeeds.cs`.

use super::super::desk::span_words;
use super::super::port_feeds::{Section, SectionView};
use super::super::void_offer::IC_RATE;
use super::parties::number;
use super::*;

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = |section| feeds.port.view(TRAVEL, section, &Params::new());
    let mut lines = match view("journey") {
        SectionView::NotHere => vec![
            DeskLine::Heading("Your Journey".into()),
            DeskLine::Note(note("You are not traveling.")),
        ],
        held => section_rows("Your Journey", held, |section| {
            vec![journey(section.data(), &Clock::of(section, feeds.now))]
        }),
    };
    let title = "Checkpoint Watch & Interception";
    lines.extend(section_rows(title, view("watch"), |section| {
        let watch = section.data();
        let mut lines = vec![watching(watch)];
        let empty = "No road out of here has a checkpoint you could watch.";
        lines.extend(grouped_rows(&watch["checkpoints"], empty, |row| {
            vec![lookout(row)]
        }));
        lines.push(vehicle(watch));
        lines.push(waiting(watch));
        let clock = Clock::of(section, feeds.now);
        lines.extend(grouped_rows(&watch["holding"], "You hold nobody.", |row| {
            vec![hold(row, &clock)]
        }));
        lines
    }));
    lines
}

/// The clocks of an answer, and the seconds since then.
pub(super) struct Clock {
    now_ic: Option<i64>,
    now_utc: Option<i64>,
    passed: i64,
}

impl Clock {
    pub(super) fn of(section: &Section, now: i64) -> Self {
        let header = section.frame();
        let now_utc = header["now_utc"].as_i64();
        Self {
            now_ic: header["now_ic"].as_i64(),
            now_utc,
            passed: now_utc.map_or(0, |read| now.saturating_sub(read).max(0)),
        }
    }

    /// The real seconds until a moment of the IC clock.
    pub(super) fn to_ic(&self, at: &Value) -> Option<i64> {
        let left = at.as_i64()?.saturating_sub(self.now_ic?);
        Some(left.div_euclid(IC_RATE).saturating_sub(self.passed))
    }

    /// Whether a moment of the IC clock had passed when the server made the answer.
    pub(super) fn had_passed_ic(&self, at: &Value) -> bool {
        at.as_i64()
            .zip(self.now_ic)
            .is_some_and(|(at, now)| at <= now)
    }

    fn to_utc(&self, at: &Value) -> Option<i64> {
        let left = at.as_i64()?.saturating_sub(self.now_utc?);
        Some(left.saturating_sub(self.passed))
    }
}

fn in_time(left: Option<i64>) -> String {
    match left {
        None => format!("at an {UNKNOWN} time"),
        Some(left) if left > 0 => format!("in about {}", span_words(left)),
        Some(_) => "now".to_owned(),
    }
}

fn row<'a>(key: String, label: String, act: RowAct, detail: Vec<String>) -> DeskLine<'a> {
    DeskLine::Row(FeedRow {
        key,
        title: label.clone(),
        label,
        act,
        detail: Box::new(move || detail.iter().cloned().map(Line::raw).collect()),
    })
}

/// Its name, or what stands for a road that has none.
fn on_road(row: &Value, before: &str, unnamed: &str) -> String {
    match row.get("way") {
        Some(Value::Null) => unnamed.to_owned(),
        _ => format!("{before}{}", word(row, "way")),
    }
}

fn journey<'a>(row_of: &Value, clock: &Clock) -> DeskLine<'a> {
    let act = cancel(row_of);
    let vehicle = word(row_of, "vehicle");
    let (title, mut detail) = match row_of["kind"].as_str() {
        Some("ship") => (
            format!("Aboard the {vehicle}, under way"),
            vec![
                "+travel/status says where she is bound and when she arrives.".to_owned(),
                "She may have docked since. r: refresh looks again.".to_owned(),
            ],
        ),
        Some("stranded") => {
            let at = match row_of.get("at") {
                Some(Value::Null) => "Where on the road is not known any more.".to_owned(),
                _ => format!("At {}.", word(row_of, "at")),
            };
            let ends = "+travel lists the ends of the road that you can go to.";
            (
                on_road(row_of, "Stopped on the ", "Stopped on the way"),
                vec![at, ends.to_owned()],
            )
        }
        Some("vehicle") => (
            format!("Aboard the {vehicle}{}", on_road(row_of, ", on the ", "")),
            on_the_road(row_of, clock),
        ),
        Some("road") => (
            on_road(row_of, "On the ", "On the way"),
            on_the_road(row_of, clock),
        ),
        _ => (format!("Your journey: {UNKNOWN}"), Vec::new()),
    };
    if let RowAct::Send {
        gate: Gate::Open, ..
    } = &act
    {
        let ends = if row_of["turns_back"] == true {
            "Turning back takes you to the room you left."
        } else {
            "Stopping here leaves you on the road, where you are."
        };
        detail.push(ends.to_owned());
    }
    row("journey".to_owned(), title, act, detail)
}

/// Nothing for a passenger: the journey is the vehicle's, and the server's reason for that is that they do not
/// travel.
fn cancel(row_of: &Value) -> RowAct {
    if row_of["can_cancel"] == false {
        return RowAct::Read;
    }
    let back = row_of["turns_back"].as_bool();
    let gate = match Gate::of(row_of, "can_cancel") {
        // Nobody stays on the road without having been told (Q-53-7).
        Gate::Open if back.is_none() => Gate::Shut(
            "The server did not say whether it takes you back or leaves you on the road."
                .to_owned(),
        ),
        gate => gate,
    };
    let act = if back == Some(false) {
        "Stop here, on the road"
    } else {
        "Turn back to the room you left"
    };
    sends(gate, act.to_owned(), Some("+travel/cancel".to_owned()))
}

fn on_the_road(row_of: &Value, clock: &Clock) -> Vec<String> {
    let at = word(row_of, "at");
    let held = row_of.get("held");
    let is_held = held.is_some_and(|held| !held.is_null());
    let mut lines = vec![match held {
        None => format!("Past {at}. Whether somebody stopped it: {UNKNOWN}"),
        Some(Value::Null) => format!("Past {at}."),
        Some(held) => {
            let ago = clock.to_ic(&held["since_ic"]).map_or_else(
                || format!("at an {UNKNOWN} time"),
                |left| format!("{} ago", span_words(-left)),
            );
            format!("Stopped at {at} by {}, {ago}.", word(held, "by_name"))
        }
    }];
    // Nobody knows the hour of a journey that is held.
    match row_of.get("next") {
        None => lines.push(format!("Next: {UNKNOWN}")),
        Some(Value::Null) => {}
        Some(next) => {
            let when = in_time(clock.to_ic(&next["due_ic"]));
            let when = if is_held {
                String::new()
            } else {
                format!(", {when}")
            };
            lines.push(format!("Next is {}{when}.", word(next, "name")));
        }
    }
    if !is_held {
        let when = in_time(clock.to_ic(&row_of["arrival_ic"]));
        lines.push(format!("Arrives {when}."));
    }
    match row_of.get("destination") {
        None => lines.push(format!("Where you go: {UNKNOWN}")),
        Some(Value::Null) => {}
        Some(_) => lines.push(format!("You go to {}.", word(row_of, "destination"))),
    }
    lines
}

fn ways(row_of: &Value) -> String {
    let Some(ways) = row_of["ways"].as_array() else {
        return format!("On: {UNKNOWN}");
    };
    let ways: Vec<String> = ways
        .iter()
        .map(|way| clean(way.as_str().unwrap_or(UNKNOWN)))
        .collect();
    format!("On the {}.", ways.join(", the "))
}

/// The checkpoint that the player watches.
fn watching<'a>(watch: &Value) -> DeskLine<'a> {
    let (label, act, detail) = match watch.get("watching") {
        None => (
            format!("What you watch: {UNKNOWN}"),
            RowAct::Read,
            Vec::new(),
        ),
        Some(Value::Null) => (
            "You watch no checkpoint".to_owned(),
            RowAct::Read,
            Vec::new(),
        ),
        Some(row_of) => (
            format!("You watch {}", word(row_of, "checkpoint")),
            sends(
                Gate::Open,
                "End the watch".to_owned(),
                Some("+stakeout/end".to_owned()),
            ),
            vec![
                ways(row_of),
                "Whatever comes along stops in front of you.".to_owned(),
            ],
        ),
    };
    row("watching".to_owned(), label, act, detail)
}

/// A checkpoint that `+stakeout` lists from here. The command takes a whole name before a part of another's.
fn lookout<'a>(row_of: &Value) -> DeskLine<'a> {
    let name = word(row_of, "name");
    let command = row_of["name"]
        .is_string()
        .then(|| format!("+stakeout {name}"));
    let act = sends(
        Gate::of(row_of, "can_watch"),
        format!("Go and watch {name}"),
        command,
    );
    let label = format!("    Watch {name}");
    row(format!("watch {name}"), label, act, vec![ways(row_of)])
}

fn vehicle<'a>(watch: &Value) -> DeskLine<'a> {
    let key = "vehicle here".to_owned();
    match watch.get("vehicle_here") {
        None => row(
            key,
            format!("A vehicle here: {UNKNOWN}"),
            RowAct::Read,
            Vec::new(),
        ),
        Some(Value::Null) => {
            let again = "r: refresh looks again.".to_owned();
            let label = "No vehicle stands here".to_owned();
            row(key, label, RowAct::Read, vec![again])
        }
        Some(here) => {
            let name = word(here, "name");
            let act = sends(
                Gate::of(here, "can_hold"),
                format!("Hold {name}"),
                number(here).map(|id| format!("+intercept {id}")),
            );
            let board = vec![
                "Board it and it will take you.".to_owned(),
                "It may have left since. r: refresh looks again.".to_owned(),
            ];
            row(key, format!("{name} stands here"), act, board)
        }
    }
}

fn release(who: &Value, act: String) -> RowAct {
    let command = number(who).map(|id| format!("+intercept/release {id}"));
    sends(Gate::Open, act, command)
}

fn waiting<'a>(watch: &Value) -> DeskLine<'a> {
    let (label, act, detail) = match watch.get("waiting_for") {
        None => (
            format!("Whom you wait for: {UNKNOWN}"),
            RowAct::Read,
            Vec::new(),
        ),
        Some(Value::Null) => ("You wait for nobody".to_owned(), RowAct::Read, Vec::new()),
        Some(other) => {
            let name = word(other, "name");
            (
                format!("You wait for {name}"),
                release(other, format!("Stop waiting for {name}")),
                vec!["If they come to where you are, you stop them.".to_owned()],
            )
        }
    };
    row("waiting for".to_owned(), label, act, detail)
}

fn hold<'a>(row_of: &Value, clock: &Clock) -> DeskLine<'a> {
    let name = word(row_of, "name");
    let ends = match row_of["by"].as_str() {
        Some("stakeout") => "It lasts as long as somebody stays at the checkpoint.".to_owned(),
        by => {
            let left = by.filter(|by| *by == "intercept");
            let left = left.and_then(|_| clock.to_utc(&row_of["ends_utc"]));
            format!("It ends by itself {}.", in_time(left))
        }
    };
    row(
        format!("hold {}", word(row_of, "id")),
        format!("You hold {name} at {}", word(row_of, "at")),
        release(row_of, format!("Let {name} go")),
        vec![ends],
    )
}
