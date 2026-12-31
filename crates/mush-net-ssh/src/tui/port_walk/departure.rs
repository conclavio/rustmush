//! **What the server says of the voyage that the player is about to make** (doc 53 unit CL.34): the check of the
//! quest's departure, and the ports of the Sailing tab.

use std::borrow::Cow;

use super::super::app::system_clock;
use super::super::passage::{Destination, Passage, Passages, departure_line, departure_style};
use super::super::port_feeds::{PortFeedStore, PortSections};
use super::super::quests::{KNOWN_DESTINATIONS, MINING_SITES, NO_RIG};
use super::super::render::wrap_spans;
use super::*;

/// What fits in one row of the drawer's log at the narrowest terminal, which has 120 columns.
const LOG_WIDTH: usize = 66;

/// The voyage that the tracked quest asks for, and its cargo.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestDeparture {
    pub passage: Passage,
    pub propellant_ok: bool,
    pub provisions_ok: bool,
    pub cargo_needs_buy: bool,
    pub cargo_label: String,
    /// `metals 2/5`, or nothing when no cargo is asked for or all of it is aboard.
    pub cargo_gap: String,
    pub cargo_ok: bool,
    /// Nothing is known to be missing. Whether she can leave is the passage's to say.
    pub stocked: bool,
}

impl PortWalkState {
    /// What the server said when the screen was last drawn.
    pub(super) fn passages(&self) -> Cow<'_, Passages> {
        // Without a server, every voyage of a test is a short hop.
        #[cfg(test)]
        if self.hops {
            let stowage = &self.stowage;
            return Cow::Owned(Passages::hops(stowage.reaction_kg, stowage.stores_days));
        }
        Cow::Borrowed(&self.passages)
    }

    fn aboard(&self) -> (i64, i64) {
        let tank = self.stowage.reaction_kg.max(0) / 1000;
        (tank, self.stowage.stores_days.max(0))
    }

    /// The ports whose passages the screen reads. The passage of a ship that has left is no news, so nobody asks
    /// for it. `others` are those of the quest cards, the ones that matter most first.
    #[must_use]
    pub fn passage_ports(&self, others: Vec<String>) -> Vec<String> {
        if !self.stowage_loaded || self.place.passage().is_some() {
            return Vec::new();
        }
        let on_tab = self.drawer == Some(PortDrawerKind::Sailing);
        let tab = self
            .sail_to()
            .filter(|port| on_tab && self.clears_for(&port.venue))
            .map(|port| port.venue.clone());
        let quest = self.sailing_quest_target_code().map(str::to_owned);
        let mut ports: Vec<String> = Vec::new();
        for port in quest.into_iter().chain(tab).chain(others) {
            if !ports.contains(&port) {
                ports.push(port);
            }
        }
        ports
    }

    /// The same as requests.
    #[must_use]
    pub fn passages_shown(&self, ports: &[String]) -> Vec<PortSections> {
        let on_tab = self.drawer == Some(PortDrawerKind::Sailing);
        Passages::shows(ports, self.aim().as_ref(), on_tab)
    }

    /// Whether any of them says something else than before.
    pub fn observe_passages(&mut self, feeds: &PortFeedStore, ports: &[String]) -> bool {
        let passages = Passages::read(feeds, ports, self.aim());
        let news = passages != self.passages;
        self.passages = passages;
        self.keep_arrival();
        news
    }

    /// Whether there is enough fuel, and enough provisions, for the voyage to this port.
    pub(super) fn has_for(&self, port: &str) -> (bool, bool) {
        let (tank, stores) = self.aboard();
        self.passages().to(port).has(tank, stores)
    }

    /// What a card says of the voyage to this port.
    #[must_use]
    pub fn departure_to(&self, port: &str, label: &str) -> String {
        departure_line(&self.passages().to(port), self.aboard(), "", label, "")
    }

    /// How much of the stores or the fuel that the voyage needs is not aboard yet.
    pub(super) fn restock_qty(&self, slug: &str) -> i64 {
        let passage = self.quest_departure().map(|quest| quest.passage);
        let passage = passage.unwrap_or_default();
        let (tank, stores) = self.aboard();
        let (needed, least, has) = match slug {
            "propellant" => (passage.tank_needed, 5, tank),
            _ => (passage.stores_needed, 10, stores),
        };
        (needed.unwrap_or(0).max(least) - has).max(1)
    }

    /// The check of the departure that the tracked quest asks for.
    #[must_use]
    pub fn quest_departure(&self) -> Option<QuestDeparture> {
        let is_pre_mine =
            self.is_pre_mine_surface_expedition() && !(self.aboard_ship && self.settled_pad);
        let has_ore = self.quest_mining_ore_stowed() == Some(true);
        if !self.stowage_loaded || (self.quest_dest_port.is_none() && !has_ore && !is_pre_mine) {
            return None;
        }
        let port = self.sailing_quest_target_code().unwrap_or("ceres");
        let passage = self.passages().to(port);
        let (tank, stores) = self.aboard();
        let (propellant_ok, provisions_ok) = passage.has(tank, stores);
        let need = self.quest_trade_need.as_ref();
        let need = need
            .filter(|need| !["propellant", "provisions"].contains(&need.commodity_slug.as_str()));
        let cargo_label = need.map(|need| need.commodity_slug.replace('_', " "));
        let gap = need.and_then(|need| {
            let have = need.counted_aboard(self.hold_commodity_quantity(&need.commodity_slug));
            let target = need.target_quantity.max(1);
            (have < target)
                .then(|| format!("{} {have}/{target}", need.commodity_slug.replace('_', " ")))
        });
        let cargo_ok = gap.is_none();
        Some(QuestDeparture {
            passage,
            propellant_ok,
            provisions_ok,
            cargo_needs_buy: need.is_some_and(|need| need.wants_buy),
            cargo_label: cargo_label.unwrap_or_default(),
            cargo_gap: gap.unwrap_or_default(),
            cargo_ok,
            stocked: propellant_ok && provisions_ok && cargo_ok,
        })
    }

    /// The words of the Sailing tab for the port that it is on.
    #[cfg(test)]
    pub(in crate::tui) fn sailing_check(&self, width: usize) -> String {
        let lines = self.departure_lines(width);
        lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join(" ")
    }

    /// Whether she can clear for this port from where she lies.
    pub(super) fn clears_for(&self, venue: &str) -> bool {
        let passages = self.passages();
        let ports = passages.ports.as_ref();
        ports.is_some_and(|ports| ports.iter().any(|port| port.venue == venue))
    }

    /// The ports that she can clear for, the quest's first. A departure can be filed for every port once she leaves from
    /// another one first, and the server checks the route from there.
    pub(super) fn sailing_ports(&self) -> Vec<Destination> {
        let quest = self.sailing_quest_target_code();
        let is_quest = |port: &Destination| Some(port.venue.as_str()) == quest;
        let mut ports = self.passages().ports.clone().unwrap_or_default();
        if self.is_later_leg() {
            for (venue, name, _) in KNOWN_DESTINATIONS {
                if !ports.iter().any(|port| port.venue == venue) {
                    ports.push(Destination {
                        venue: venue.to_owned(),
                        name: name.to_owned(),
                        is_site: false,
                        about: None,
                    });
                }
            }
        }
        ports.sort_by_key(|port| !is_quest(port));
        ports
    }

    /// The port that the Sailing tab is on: the one picked, when she can clear for it, else the first.
    pub(super) fn sail_to(&self) -> Option<Destination> {
        let ports = self.sailing_ports();
        let picked = ports
            .iter()
            .find(|port| Some(&port.venue) == self.picked_port.as_ref());
        picked.or(ports.first()).cloned()
    }

    /// The next port of the tab, or the one before.
    pub(super) fn step_port(&mut self, down: bool) {
        let ports = self.sailing_ports();
        let current = self.sail_to();
        let at = ports
            .iter()
            .position(|port| Some(port) == current.as_ref())
            .unwrap_or(0);
        let next = if down {
            (at + 1).min(ports.len().saturating_sub(1))
        } else {
            at.saturating_sub(1)
        };
        let next = ports.get(next).map(|port| port.venue.clone());
        self.picked_port = next.or(self.picked_port.take());
        self.keep_arrival();
    }

    /// `u` leaves for the port on its second press, when the server lets her. The drawer says why not, and the server is
    /// asked once more.
    pub(super) fn undock(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let Some(to) = self.sail_to() else {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!("[Sailing] {}", self.no_port()));
            return;
        };
        if !self.clears_for(&to.venue) {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!("[Sailing] She cannot clear for {} now.", to.name));
            return;
        }
        let passage = self.passage_to(&to);
        let port = self.port_words(&to);
        let command = format!("+ship/undock {port}");
        let arm_key = format!("sailing:undock:{port}");
        if passage.can_depart != Some(true) {
            self.armed_drawer_action.disarm();
            out.ask_passages = true;
            self.push_drawer_log(format!(
                "[Sailing] {} {} The server was asked again.",
                passage.tag,
                passage.why()
            ));
        } else if self.drops_old_hour(&passage, out) {
            // The next press reads the new answer.
        } else if self.is_held_down(&arm_key, now) {
            // The first press waits on.
        } else if self.is_second(&arm_key, now) {
            self.picked_port = Some(to.venue);
            self.forget_arrival();
            self.push_drawer_log(format!("> {command}"));
            out.commands.push(command);
        } else {
            let figures = passage.leaving_words(system_clock(), false, true);
            self.ask_again(arm_key, &figures, "u", &command, now);
        }
    }

    /// Enter puts a departure for the port on the sailing plan on its second press (the owner's ruling of 2026-12-26).
    pub(super) fn file_departure(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        if !self.has_room_in_plan(1) {
            self.armed_drawer_action.disarm();
            return;
        }
        let Some(to) = self.sail_to() else {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!("[Sailing] {}", self.no_port()));
            return;
        };
        // After another departure on the plan, the figures of this berth are those of another leg.
        let at_once = self.filed.leaves_at_once();
        let at_once = at_once.filter(|_| self.clears_for(&to.venue));
        let passage = self.passage_to(&to);
        if at_once == Some(true) && self.drops_old_hour(&passage, out) {
            return;
        }
        let port = self.port_words(&to);
        let command = format!("+ship/order depart {port}");
        let arm_key = format!("sailing:depart:{port}");
        if self.is_held_down(&arm_key, now) {
            return;
        }
        if self.is_second(&arm_key, now) {
            out.refresh_trade = true;
            self.forget_arrival();
            self.push_drawer_log(format!("[Sailing] {}: {command}", to.name));
            out.commands.push(command);
            return;
        }
        let figures = at_once.map_or_else(String::new, |at_once| {
            passage.leaving_words(system_clock(), false, at_once)
        });
        self.ask_again(arm_key, &figures, "Enter", &command, now);
    }

    /// The first press of an act of the Sailing tab. The log cuts each entry at the edge and shows the last ones, so the
    /// words go in row by row, and how to go on comes last.
    pub(super) fn ask_again(
        &mut self,
        arm_key: String,
        figures: &str,
        key: &str,
        command: &str,
        now: Instant,
    ) {
        self.armed_drawer_action.wait(arm_key, now);
        self.asks_key.press(now);
        let asks = format!("[Confirm] Press {key} again to run {command} (any other key cancels).");
        for text in [figures.to_owned(), asks] {
            self.push_wrapped_log(text);
        }
    }

    pub(super) fn push_wrapped_log(&mut self, text: String) {
        for row in wrap_spans(&[Span::raw(text)], LOG_WIDTH) {
            self.push_drawer_log(row.iter().map(|span| span.content.as_ref()).collect());
        }
    }

    pub(super) fn no_port(&self) -> &'static str {
        if self.passages().ports.is_none() {
            "The ports that she can clear for are unknown."
        } else {
            "She can clear for no port from here."
        }
    }

    /// What the port that the tab is on is, and why one goes there, in at most `rows` rows, and whether that is all
    /// of it. Where not all of it has room, the reason to go is left out first.
    pub(in crate::tui) fn place_lines(
        &self,
        width: usize,
        rows: usize,
    ) -> (Vec<Line<'static>>, bool) {
        let Some(place) = self.sail_to().and_then(|port| port.about) else {
            return (Vec::new(), true);
        };
        let wrapped = |text| wrap_spans(&[Span::raw(text)], width);
        let (mut lines, why) = (wrapped(place.about), wrapped(place.why));
        if lines.len() > rows {
            return (Vec::new(), false);
        }
        let is_whole = lines.len() + why.len() <= rows;
        if is_whole {
            lines.extend(why);
        }
        (lines.into_iter().map(Line::from).collect(), is_whole)
    }

    /// What the tab says of the voyage to the port that it is on.
    pub(super) fn departure_lines(&self, width: usize) -> Vec<Line<'static>> {
        let Some(port) = self.sail_to() else {
            return vec![Line::styled(
                self.no_port(),
                Style::default().fg(Color::Yellow),
            )];
        };
        if !self.clears_for(&port.venue) {
            let line = format!(
                "{}: a later leg. The server checks it when it is filed.",
                port.name
            );
            let mut lines = vec![Line::styled(line, Style::default().fg(Color::Gray))];
            lines.extend(self.arrival_lines(&port, width));
            return lines;
        }
        let quest = self.quest_departure();
        let quest = quest.filter(|_| Some(port.venue.as_str()) == self.sailing_quest_target_code());
        let gap = quest.map(|quest| quest.cargo_gap).unwrap_or_default();
        // An arrival for a later leg says nothing of this berth.
        let passage = if self.is_later_leg() {
            self.passages().to(&port.venue)
        } else {
            self.passage_to(&port)
        };
        let arrival = self.arrival_lines(&port, width);
        let why = passage.why();
        let head = Passage {
            reason: String::new(),
            advice: String::new(),
            ..passage
        };
        let head = departure_line(&head, self.aboard(), &gap, &port.name, "");
        let style = departure_style(&head);
        let to_site = MINING_SITES.contains(&port.venue.as_str());
        let no_rig = if self.no_rig && to_site { NO_RIG } else { "" };
        let lines = [
            Span::styled(head, style),
            Span::styled(why, Style::default().fg(Color::Gray)),
            Span::styled(no_rig, Style::default().fg(Color::Yellow)),
        ];
        let lines = lines.into_iter().filter(|line| !line.content.is_empty());
        lines
            .flat_map(|line| wrap_spans(&[line], width))
            .map(Line::from)
            .chain(arrival)
            .collect()
    }
}
