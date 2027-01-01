//! **Choosing a passage** (doc 53 unit CL.34), from `port.passage`. The server works out the burn, the stores
//! and the time for the player's own ship at the load that she has, and says whether she can leave. This only
//! puts it into words. The twins are `web/src/lib/tacsim/passage.ts` and Unity's `TacSimPassage.cs`, and
//! `fixtures/passage.json` has the same words for all three.
//!
//! The terminal plans nothing (Q-53-26): it shows the verdict, the reason, and the ports that she can clear for.

use std::collections::BTreeMap;

use ratatui::style::{Color, Modifier, Style};
use serde_json::{Value, json};

use super::place_about::PlaceAbout;
use super::port_feeds::{Params, PortFeedStore, PortSections, SectionView, Trouble};
use super::render::{clean, hhmm};
use super::rig_doing::ic_rate;
use arrivals::{Arrival, saves_words};

pub const PASSAGE_FEED: &str = "port.passage";
/// The one part of an answer that can be `null`. A request names no sections.
pub const PASSAGE: &[&str] = &["passage"];
/// What a passage goes by, for nothing counts it: where the ship is, what is in her, and the money.
pub const PASSAGE_GOES_BY: [&str; 3] =
    ["port.fleet/hulls", "port.trade/ship", "port.trade/balance"];
/// A player gets eight passages at once, so no more than these are asked for.
const MOST_SHOWN: usize = 6;

/// A port that she can clear for from where she lies.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Destination {
    pub venue: String,
    pub name: String,
    pub is_site: bool,
    pub about: Option<PlaceAbout>,
}

pub mod arrivals;

/// One voyage, as the server has it for her now.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Passage {
    /// What the cards show first, such as `[FUEL SHORT]`.
    pub tag: String,
    /// `Fuel 42/59 t (17 t short) · Provisions 146/10 d`, or nothing without figures.
    pub supplies: String,
    /// `4.0 IC days, ~4h 01m real`, or nothing.
    pub time: String,
    /// Why she cannot leave, in the server's words.
    pub reason: String,
    /// With what she can leave when something is short, or nothing: the arrival that fits, or a throttle for a mining site.
    pub advice: String,
    /// Whether `+ship/undock` takes her now. None is unknown.
    pub can_depart: Option<bool>,
    pub tank_short: Option<i64>,
    pub stores_short: Option<i64>,
    pub tank_needed: Option<i64>,
    pub stores_needed: Option<i64>,
    /// The name of the port, and what the leg itself takes: for the line under the question before she leaves.
    pub name: String,
    pub burn: Option<i64>,
    /// The fuel that stays aboard for maneuvers, beside the burn. It is in `tank_needed`.
    pub maneuver: Option<i64>,
    pub tank: Option<i64>,
    pub crew_days: Option<i64>,
    pub stores: Option<i64>,
    /// How long she takes by the player's own clock.
    pub real_secs: Option<i64>,
    /// The second when she is there, for an hour of the clock that was asked for and can be kept.
    pub arrives_utc: Option<i64>,
    /// The second of the answer when an hour of the clock was asked for. Its figures change as time passes.
    pub hour_said_utc: Option<i64>,
    pub duty: String,
    /// What she can choose instead, the soonest first. It does not depend on what was asked.
    pub arrivals: Vec<Arrival>,
    /// What a later arrival than this one saves, or nothing.
    pub saves: String,
}

impl Default for Passage {
    fn default() -> Passage {
        Passage::waits("The server was asked for the passage.")
    }
}

impl Passage {
    fn waits(reason: &str) -> Passage {
        Passage {
            tag: "[UNKNOWN]".to_owned(),
            supplies: String::new(),
            time: String::new(),
            reason: reason.to_owned(),
            advice: String::new(),
            can_depart: None,
            tank_short: None,
            stores_short: None,
            tank_needed: None,
            stores_needed: None,
            name: String::new(),
            burn: None,
            maneuver: None,
            tank: None,
            crew_days: None,
            stores: None,
            real_secs: None,
            arrives_utc: None,
            hour_said_utc: None,
            duty: String::new(),
            arrivals: Vec::new(),
            saves: String::new(),
        }
    }

    #[must_use]
    pub fn read(view: &SectionView) -> Passage {
        match view {
            SectionView::Loading => Passage::default(),
            SectionView::NotHere => Passage::waits("There is no passage to ask for here."),
            SectionView::Failed(Trouble::NoAnswer) => Passage::waits("The server did not answer."),
            SectionView::Failed(Trouble::Refused(line)) => Passage::waits(line),
            SectionView::Data(section) => Passage::of(section.frame()),
        }
    }

    fn of(frame: &Value) -> Passage {
        let now_utc = frame["now_utc"].as_i64().unwrap_or(0);
        let arrive = frame["params"]["arrive"].as_str().unwrap_or_default();
        let by_the_clock = arrive.starts_with(|c: char| c.is_ascii_digit());
        let hour_said_utc = by_the_clock.then_some(now_utc);
        let row = match frame.get("passage") {
            None => return Passage::waits("unknown"),
            Some(Value::Null) => {
                return Passage {
                    tag: "[NO PASSAGE]".to_owned(),
                    hour_said_utc,
                    ..Passage::waits(&words(frame, "refused_text").unwrap_or_default())
                };
            }
            Some(row) => row,
        };
        let number = |key: &str| row[key].as_i64();
        let can_depart = row["can_depart"].as_bool();
        let (tank_short, stores_short) = (number("tank_short_t"), number("stores_short_crew_days"));
        let (tank_needed, stores_needed) =
            (number("tank_needed_t"), number("stores_needed_crew_days"));
        let reason = words(row, "plan_blocked_text").or_else(|| words(row, "depart_blocked_text"));
        let reason = reason
            .filter(|_| can_depart != Some(true))
            .unwrap_or_default();
        let (tank, stores) = (number("tank_t"), number("stores_crew_days"));
        let ic_secs = number("total_ic_secs");
        let rate = ic_rate(frame);
        let supplies = if tank_needed.is_none() && stores_needed.is_none() {
            String::new()
        } else {
            format!(
                "Fuel {} · Provisions {}",
                supply(tank, tank_needed, tank_short, "t"),
                supply(stores, stores_needed, stores_short, "d"),
            )
        };
        let fits = &row["throttle_that_fits"];
        let arrivals = Arrival::list(row, rate);
        let is_short = tank_short.max(stores_short).is_some_and(|short| short > 0);
        // The line with which `+ship/undock` refuses for want of fuel says what fits too.
        let is_said = |line: &str| line.starts_with("Arrival:") || line.starts_with("Throttle:");
        let advice = if reason.lines().any(is_said) {
            String::new()
        } else if let Some(throttle) = fits["throttle_permille"].as_i64() {
            format!(
                "At throttle {throttle} what is aboard is enough: {} t of fuel and {} d of provisions.",
                fits["burn_t"], fits["crew_days"]
            )
        } else {
            let fits = is_short.then(|| Arrival::fits_words(&arrivals, now_utc));
            fits.flatten().unwrap_or_default()
        };
        let real_secs = ic_secs.map(|secs| secs / rate);
        Passage {
            tag: tag_of(can_depart, tank_short, stores_short),
            supplies,
            time: ic_secs.map_or_else(String::new, |secs| time_words(secs, rate)),
            reason,
            advice,
            can_depart,
            tank_short,
            stores_short,
            tank_needed,
            stores_needed,
            name: words(&row["to"], "port_name").unwrap_or_default(),
            burn: number("burn_t"),
            maneuver: number("maneuver_t"),
            tank,
            crew_days: number("crew_days"),
            stores,
            real_secs,
            arrives_utc: real_secs
                .filter(|_| by_the_clock)
                .map(|secs| now_utc.saturating_add(secs)),
            hour_said_utc,
            duty: words(row, "duty_estimate_text").unwrap_or_default(),
            saves: saves_words(&arrivals, ic_secs, number("burn_t"), rate),
            arrivals,
        }
    }

    /// **What a player reads before the second press of a departure** (Q-53-7, the owner's ruling of 2026-12-26):
    /// where she goes, how long it takes, when she is there, and what it takes. One that `has_hour` of its own has no
    /// time of arrival, and neither has one that does not leave `at_once`: the orders before it can change her load too.
    /// Nothing while the port or the time is unknown, and the question never waits for it.
    #[must_use]
    pub fn leaving_words(&self, now_utc: i64, has_hour: bool, at_once: bool) -> String {
        let Some(secs) = self.real_secs.filter(|_| !self.name.is_empty()) else {
            return String::new();
        };
        // The figures for an hour of the clock are those of a ship that leaves now.
        if self.arrives_utc.is_some() && (has_hour || !at_once) {
            return String::new();
        }
        let there = if has_hour || !at_once {
            String::new()
        } else {
            let there = self.arrives_utc.unwrap_or(now_utc.saturating_add(secs));
            let (there, day) = there_words(now_utc, there);
            format!(", there about {there} {day}")
        };
        let takes = |need: Option<i64>, have: Option<i64>, what: &str| {
            Some(format!("{} of {} {what}", need?, have?))
        };
        let takes = [
            takes(self.burn, self.tank, "t of fuel"),
            takes(self.crew_days, self.stores, "d of provisions"),
        ];
        let takes: Vec<_> = takes.into_iter().flatten().collect();
        let load = if at_once { "" } else { "At her load now: " };
        let mut line = format!("{load}{}: {}{there}.", self.name, self.time);
        if !takes.is_empty() {
            line = format!("{line} Takes {}.", takes.join(" and "));
        }
        if let Some(maneuver) = self.maneuver.filter(|tonnes| *tonnes > 0)
            && self.burn.is_some()
            && self.tank.is_some()
        {
            line = format!("{line} {maneuver} t of fuel stays aboard for maneuvers.");
        }
        if !self.duty.is_empty() {
            line = format!("{line} Duty about {}.", self.duty);
        }
        line
    }

    /// The reason and the advice in one line, or nothing.
    #[must_use]
    pub fn why(&self) -> String {
        let words = [self.reason.as_str(), self.advice.as_str()];
        let words: Vec<_> = words.into_iter().filter(|word| !word.is_empty()).collect();
        words.join(" ").replace('\n', " ")
    }

    /// Whether nothing is known to be missing. Whether she can leave is the server's to say. Without a figure of the
    /// server, only an empty tank or locker is a lack.
    #[must_use]
    pub fn has(&self, tank_t: i64, stores_d: i64) -> (bool, bool) {
        (
            self.tank_short.map_or(tank_t > 0, |short| short == 0),
            self.stores_short.map_or(stores_d > 0, |short| short == 0),
        )
    }

    /// `+17 t fuel, +6 d provisions`, or nothing.
    #[must_use]
    pub fn missing(&self) -> String {
        let fuel = self.tank_short.filter(|short| *short > 0);
        let stores = self.stores_short.filter(|short| *short > 0);
        let fuel = fuel.map(|short| format!("+{short} t fuel"));
        let stores = stores.map(|short| format!("+{short} d provisions"));
        fuel.into_iter()
            .chain(stores)
            .collect::<Vec<_>>()
            .join(", ")
    }
}

/// `07:10 UTC` and `tomorrow`, of the second `there`.
fn there_words(now_utc: i64, there: i64) -> (String, String) {
    let days = there
        .div_euclid(86_400)
        .saturating_sub(now_utc.div_euclid(86_400));
    let day = match days {
        ..=0 => "today".to_owned(),
        1 => "tomorrow".to_owned(),
        days => format!("in {days} days"),
    };
    (format!("{} UTC", hhmm(there)), day)
}

/// What a card says of a departure: the verdict, what the voyage takes with what is short, and why she cannot
/// leave. `cargo` names the quest cargo that is still short, and `desk` says where to buy.
#[must_use]
pub fn departure_line(
    passage: &Passage,
    (tank_t, stores_d): (i64, i64),
    cargo: &str,
    dest: &str,
    desk: &str,
) -> String {
    let aboard = format!("Fuel {tank_t} t · Provisions {stores_d} d");
    let supplies = [&passage.supplies, &aboard]
        .into_iter()
        .find(|line| !line.is_empty());
    let tag = if cargo.is_empty() {
        &passage.tag
    } else {
        "[CARGO MISSING]"
    };
    // What is missing comes right behind the tag, where no bar cuts it off.
    let cargo = if cargo.is_empty() {
        String::new()
    } else {
        format!("✗ {cargo} · ")
    };
    let head = format!(
        "{tag} {cargo}{} → {dest}",
        supplies.map_or("", String::as_str)
    );
    let parts = [head.as_str(), &passage.time, desk];
    let parts: Vec<_> = parts.into_iter().filter(|part| !part.is_empty()).collect();
    let line = format!("{} {}", parts.join(" · "), passage.why());
    line.trim_end().to_owned()
}

/// The part of such a line that a bar has room for: the verdict and the supplies.
#[must_use]
pub fn bar_words(line: &str) -> &str {
    line.split(" → ").next().unwrap_or(line)
}

/// The tag at the start of such a line.
#[must_use]
pub fn tag_in(line: &str) -> &str {
    line.find(']').map_or("", |end| &line[..=end])
}

/// Green when the server says that she can leave, and otherwise the color of a lack.
#[must_use]
pub fn departure_style(line: &str) -> Style {
    let ready = line.starts_with("[READY TO LEAVE]");
    let color = if ready {
        Color::Green
    } else {
        Color::LightYellow
    };
    Style::new().fg(color).add_modifier(Modifier::BOLD)
}

/// The port, and what `arrive=` takes.
pub type Aim = (String, String);

/// The passages that the screen reads, and the ports that she can clear for.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Passages {
    to: BTreeMap<String, Passage>,
    /// The one with an arrival that the player chose.
    aimed: Option<(Aim, Passage)>,
    /// None while nobody has said.
    pub ports: Option<Vec<Destination>>,
}

impl Passages {
    /// The requests for the voyages to these ports, and for the list of ports when a window shows it.
    #[must_use]
    pub fn shows(ports: &[String], aim: Option<&Aim>, list: bool) -> Vec<PortSections> {
        let list = list.then(Params::new);
        let ports = ports.iter().take(MOST_SHOWN).map(|port| params(port, ""));
        list.into_iter()
            .chain(ports)
            .chain(aim.map(|(port, arrive)| params(port, arrive)))
            .map(|params| PortSections {
                params,
                ..PortSections::new(PASSAGE_FEED, PASSAGE)
            })
            .collect()
    }

    #[must_use]
    pub fn read(feeds: &PortFeedStore, ports: &[String], aim: Option<Aim>) -> Passages {
        let view = |params: &Params| feeds.view(PASSAGE_FEED, PASSAGE[0], params);
        let to = ports.iter().take(MOST_SHOWN);
        let to = to.map(|port| (port.clone(), Passage::read(view(&params(port, "")))));
        let aimed = aim.map(|aim| {
            let passage = Passage::read(view(&params(&aim.0, &aim.1)));
            (aim, passage)
        });
        let list = match view(&Params::new()) {
            SectionView::Data(section) => section.frame()["destinations"].as_array(),
            _ => None,
        };
        Passages {
            to: to.collect(),
            aimed,
            ports: list.map(|rows| rows.iter().map(destination).collect()),
        }
    }

    /// When the server answered for the hour that the player wrote.
    #[must_use]
    pub fn hour_said_utc(&self) -> Option<i64> {
        self.aimed.as_ref()?.1.hour_said_utc
    }

    /// Unknown, without a reason, for a port that nobody asks about.
    #[must_use]
    pub fn to(&self, port: &str) -> Passage {
        let held = self.to.get(port).cloned();
        held.unwrap_or_else(|| Passage::waits(""))
    }

    /// The one that is there at `arrive`, or the soonest without it.
    #[must_use]
    pub fn at(&self, port: &str, arrive: &str) -> Passage {
        if arrive.is_empty() {
            return self.to(port);
        }
        let held = self.aimed.as_ref();
        let held = held.filter(|((to, at), _)| to == port && at == arrive);
        held.map_or_else(Passage::default, |(_, passage)| passage.clone())
    }
}

/// `arrive` is nothing for the soonest arrival.
fn params(port: &str, arrive: &str) -> Params {
    let named = [("to", port), ("arrive", arrive)].into_iter();
    let named = named.filter(|(_, value)| !value.is_empty());
    named
        .map(|(key, value)| (key.to_owned(), json!(value)))
        .collect()
}

fn destination(row: &Value) -> Destination {
    let said = |key: &str| words(row, key).unwrap_or_default();
    Destination {
        venue: said("venue"),
        name: said("port_name"),
        is_site: row["is_site"] == true,
        about: PlaceAbout::of(row),
    }
}

/// A line of the server, which keeps its second line.
fn words(row: &Value, key: &str) -> Option<String> {
    let text = row[key].as_str()?;
    Some(text.lines().map(clean).collect::<Vec<_>>().join("\n"))
}

fn tag_of(can_depart: Option<bool>, tank: Option<i64>, stores: Option<i64>) -> String {
    let is_short = |short: Option<i64>| short.is_some_and(|short| short > 0);
    let tag = match (can_depart, is_short(tank), is_short(stores)) {
        (Some(true), ..) => "[READY TO LEAVE]",
        (_, true, true) => "[FUEL AND PROVISIONS SHORT]",
        (_, true, false) => "[FUEL SHORT]",
        (_, false, true) => "[PROVISIONS SHORT]",
        (Some(false), ..) => "[NOT READY]",
        (None, ..) => "[UNKNOWN]",
    };
    tag.to_owned()
}

fn supply(have: Option<i64>, need: Option<i64>, short: Option<i64>, unit: &str) -> String {
    let known = |n: Option<i64>| n.map_or_else(|| "?".to_owned(), |n| n.to_string());
    let short = short.filter(|short| *short > 0);
    let short = short.map_or_else(String::new, |short| format!(" ({short} {unit} short)"));
    format!("{}/{} {unit}{short}", known(have), known(need))
}

/// The time of the game, and that of the player at this rate.
fn time_words(secs: i64, rate: i64) -> String {
    let secs = secs.max(0);
    let days = format!(
        "{}.{} IC days",
        (secs + 4_320) / 86_400,
        (secs + 4_320) % 86_400 / 8_640
    );
    format!("{days}, ~{} real", real_time(secs, rate))
}

/// `4h 01m`: seconds of the game's clock at this rate, by the player's own.
#[must_use]
pub fn real_time(ic_secs: i64, rate: i64) -> String {
    let minutes = ((ic_secs + 30 * rate) / (60 * rate)).max(1);
    match (minutes / 60, minutes % 60) {
        (0, minutes) => format!("{minutes}m"),
        (hours, 0) => format!("{hours}h"),
        (hours, minutes) => format!("{hours}h {minutes:02}m"),
    }
}

#[cfg(test)]
pub mod tests;
