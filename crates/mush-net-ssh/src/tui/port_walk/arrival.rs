//! **When she is to be there** (doc 54 unit DP.2): the arrival that the Sailing tab leaves, files and plots with.
//! `a` steps through those that the server says, and `h` takes an hour that the player writes. Every hour is UTC, for
//! nobody here knows the player's own time.

use super::super::app::system_clock;
use super::super::passage::arrivals::{LATER_ARRIVALS, arrival_name};
use super::super::passage::{Aim, Destination, Passage};
use super::*;

/// The arrival that the player chose, for one port.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(super) struct ArrivalChoice {
    venue: String,
    /// The value of `arrive=`, or nothing for the soonest.
    arrive: String,
    /// The hour that is being written.
    writes: Option<String>,
}

/// `07:10` of what was written, or nothing.
fn hour_of(written: &str) -> Option<String> {
    let (hours, minutes) = written.split_once(':')?;
    let part = |digits: &str, below: u32| digits.parse::<u32>().ok().filter(|n| *n < below);
    let (hours, minutes) = (part(hours, 24)?, part(minutes, 60)?);
    Some(format!("{hours:02}:{minutes:02}"))
}

impl PortWalkState {
    /// What `arrive=` can take for this port, the soonest first, which is nothing. None when there is no choice.
    fn arrivals_to(&self, port: &Destination) -> Vec<String> {
        let rows: Vec<String> = if self.clears_for(&port.venue) {
            let rows = self.passages().to(&port.venue).arrivals;
            rows.into_iter().map(|row| row.arrive).collect()
        } else {
            let soonest = std::iter::once("");
            soonest.chain(LATER_ARRIVALS).map(str::to_owned).collect()
        };
        if rows.len() > 1 { rows } else { Vec::new() }
    }

    /// The value of `arrive=` for this port, or nothing for the soonest arrival.
    fn arrive_to(&self, port: &Destination) -> &str {
        let chosen = self.arrival.venue == port.venue && !self.arrivals_to(port).is_empty();
        if chosen { &self.arrival.arrive } else { "" }
    }

    /// The port and the arrival whose passage the tab reads beside the soonest.
    pub(super) fn aim(&self) -> Option<Aim> {
        let on_tab = self.drawer == Some(PortDrawerKind::Sailing);
        let port = self
            .sail_to()
            .filter(|port| on_tab && self.clears_for(&port.venue))?;
        let arrive = self.arrive_to(&port).to_owned();
        (!arrive.is_empty()).then_some((port.venue, arrive))
    }

    /// The passage to the port that the tab is on, at the arrival that is chosen.
    pub(super) fn passage_to(&self, port: &Destination) -> Passage {
        self.passages().at(&port.venue, self.arrive_to(port))
    }

    /// `ceres arrive=+8h`, as each command of a departure takes it.
    pub(super) fn port_words(&self, port: &Destination) -> String {
        match self.arrive_to(port) {
            "" => port.venue.clone(),
            arrive => format!("{} arrive={arrive}", port.venue),
        }
    }

    /// The soonest again: she has left or her departure is filed, or the port is another one.
    pub(super) fn forget_arrival(&mut self) {
        self.arrival = ArrivalChoice::default();
    }

    /// Another port has no arrival that was chosen for the one before.
    pub(super) fn keep_arrival(&mut self) {
        let port = self.sail_to().map(|port| port.venue);
        if !self.arrival.venue.is_empty() && port.as_ref() != Some(&self.arrival.venue) {
            self.forget_arrival();
        }
    }

    fn choose_arrival(&mut self, venue: String, arrive: String) {
        self.arrival = ArrivalChoice {
            venue,
            arrive,
            writes: None,
        };
    }

    /// The port that the tab is on, when there is something to choose for it. The drawer says when there is not.
    fn port_of_choice(&mut self) -> Option<Destination> {
        let port = self.sail_to()?;
        if self.arrivals_to(&port).is_empty() {
            self.push_drawer_log(format!(
                "[Sailing] There is one arrival at {}, and nothing to choose.",
                port.name
            ));
            return None;
        }
        Some(port)
    }

    /// `a` takes the next arrival, and the first after the last one or after an hour that was written.
    pub(super) fn step_arrival(&mut self) {
        let Some(port) = self.port_of_choice() else {
            return;
        };
        let rows = self.arrivals_to(&port);
        let chosen = self.arrive_to(&port);
        let at = rows.iter().position(|row| row == chosen);
        let next = at.and_then(|at| rows.get(at + 1)).cloned();
        self.choose_arrival(port.venue, next.unwrap_or_default());
    }

    /// `h` begins to write an hour.
    pub(super) fn write_hour(&mut self) {
        if let Some(port) = self.port_of_choice() {
            let arrive = self.arrive_to(&port).to_owned();
            self.choose_arrival(port.venue, arrive);
            self.arrival.writes = Some(String::new());
        }
    }

    /// Whether an hour is being written, which takes the key.
    pub(super) fn takes_hour_key(&mut self, key: &Key) -> bool {
        let Some(written) = &mut self.arrival.writes else {
            return false;
        };
        match key {
            Key::Esc => self.arrival.writes = None,
            Key::Backspace => _ = written.pop(),
            Key::Enter => match hour_of(written) {
                Some(hour) => {
                    self.arrival.arrive = hour;
                    self.arrival.writes = None;
                }
                None => self.push_drawer_log(
                    "[Sailing] Write the hour as HH:MM, in UTC, such as 07:10.".to_owned(),
                ),
            },
            Key::Char(c) if (c.is_ascii_digit() || *c == ':') && written.len() < 5 => {
                written.push(*c);
            }
            _ => {}
        }
        true
    }

    /// The arrival that is chosen, and what a later one saves. Nothing when there is no choice.
    pub(super) fn arrival_lines(&self, port: &Destination, width: usize) -> Vec<Line<'static>> {
        if self.arrivals_to(port).is_empty() {
            return Vec::new();
        }
        let style = Style::default().fg(Color::Cyan);
        if let Some(written) = &self.arrival.writes {
            let line = format!("There at (HH:MM, UTC): {written}_  Enter: take it  Esc: stop");
            return vec![Line::styled(truncate_str(&line, width), style)];
        }
        let arrive = self.arrive_to(port);
        // After another departure on the plan she has another load than here.
        let is_later = self.queue_depart && self.filed.departs();
        let (mut words, mut saves) = (arrival_name(arrive), String::new());
        if !is_later {
            let rows = self.passages().to(&port.venue).arrivals;
            if let Some(row) = rows.iter().find(|row| row.arrive == arrive) {
                words = row.words(system_clock());
            }
            saves = self.passage_to(port).saves;
        }
        [format!("Arrival: {words}  (a: next, h: an hour)"), saves]
            .into_iter()
            .filter(|line| !line.is_empty())
            .flat_map(|line| wrap_spans(&[Span::styled(line, style)], width))
            .map(Line::from)
            .collect()
    }
}
