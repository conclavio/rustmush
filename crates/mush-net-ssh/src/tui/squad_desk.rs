//! **Squad & Operations Desk Modal** (Waves P, Q, S, U & V parity for the SSH TUI).
//!
//! Provides a tabbed, Kitty-safe modal (`Alt+s` or Command Palette) covering:
//! - Party & Squadron (`+party`, `+party/create`, `+party/invite`, `+party/accept`, `+party/leave`, `+party/role`)
//! - Hull Black Box, Customs Law & Character Notes (`+hull/box`, `+law`, `+law/report`, `+notes`, `+note`)
//! - Quarters, Guests, Control Billets & Corridor Relay (`+home`, `+guest`, `+seat/list`, `+focus`, `+relay`, `+relay/outbox`, `+relay/receipts`)
//! - Atlas Travel, Checkpoint Stakeout & Command Orders (`+travel/status`, `+stakeout`, `+intercept`, `+orders`, `+orders/ack`, `+seat/activate`)
//! - Relay Foundry, Mobile Relay Fleet & Operation Muster (`+relaypair`, `+relayfleet`, `+muster`, `+muster/lock`)
//! - Tactical Field ROE & Dray-P Rig Bay (`+field`, `+field/fire`, `+field/mark`, `+field/void`, `+tv/bay`, `+tv/lease`, `+tv/quiet`)

use std::collections::VecDeque;

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph};

use super::backend::sanitize_control_sequences as sanitize;
use super::keys::Key;
use super::world_desk::DeskAction;

const LOG_CAP: usize = 120;

/// Active tab inside [`SquadDeskState`].
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum SquadDeskTab {
    #[default]
    Party,
    LogLaw,
    QuartersRelay,
    TravelCommand,
    FoundryMuster,
    FieldRigs,
}

impl SquadDeskTab {
    pub const ALL: [Self; 6] = [
        Self::Party,
        Self::LogLaw,
        Self::QuartersRelay,
        Self::TravelCommand,
        Self::FoundryMuster,
        Self::FieldRigs,
    ];

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::Party => "Party",
            Self::LogLaw => "Log & Law",
            Self::QuartersRelay => "Quarters & Relay",
            Self::TravelCommand => "Travel & Cmd",
            Self::FoundryMuster => "Foundry & Muster",
            Self::FieldRigs => "Field & Rigs",
        }
    }

    #[must_use]
    pub const fn next(self) -> Self {
        match self {
            Self::Party => Self::LogLaw,
            Self::LogLaw => Self::QuartersRelay,
            Self::QuartersRelay => Self::TravelCommand,
            Self::TravelCommand => Self::FoundryMuster,
            Self::FoundryMuster => Self::FieldRigs,
            Self::FieldRigs => Self::Party,
        }
    }

    #[must_use]
    pub const fn prev(self) -> Self {
        match self {
            Self::Party => Self::FieldRigs,
            Self::LogLaw => Self::Party,
            Self::QuartersRelay => Self::LogLaw,
            Self::TravelCommand => Self::QuartersRelay,
            Self::FoundryMuster => Self::TravelCommand,
            Self::FieldRigs => Self::FoundryMuster,
        }
    }

    /// Silent background hydration queries run on tab entry (Wave A).
    #[must_use]
    pub const fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::Party => &["+party"],
            Self::LogLaw => &["+hull/box", "+law", "+notes"],
            Self::QuartersRelay => &["+home", "+guest", "+seat/list", "+relay"],
            Self::TravelCommand => &["+travel/status", "+stakeout", "+orders", "+seat/list"],
            Self::FoundryMuster => &["+relaypair", "+relayfleet", "+muster"],
            Self::FieldRigs => &["+field", "+tv/bay"],
        }
    }
}

const PARTY_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Inspect Party Roster",
        command: "+party",
        prefill_only: false,
    },
    DeskAction {
        label: "Create Squadron...",
        command: "+party/create ",
        prefill_only: true,
    },
    DeskAction {
        label: "Invite Pilot...",
        command: "+party/invite ",
        prefill_only: true,
    },
    DeskAction {
        label: "Accept Party Invite",
        command: "+party/accept",
        prefill_only: false,
    },
    DeskAction {
        label: "Decline Party Invite",
        command: "+party/decline",
        prefill_only: false,
    },
    DeskAction {
        label: "Set Member Role...",
        command: "+party/role ",
        prefill_only: true,
    },
    DeskAction {
        label: "Leave Party",
        command: "+party/leave",
        prefill_only: false,
    },
];

const LOG_LAW_ACTIONS: [DeskAction; 6] = [
    DeskAction {
        label: "Hull Black Box Log",
        command: "+hull/box",
        prefill_only: false,
    },
    DeskAction {
        label: "Customs & Law Receipts",
        command: "+law",
        prefill_only: false,
    },
    DeskAction {
        label: "File Law Report...",
        command: "+law/report ",
        prefill_only: true,
    },
    DeskAction {
        label: "List Character Notes",
        command: "+notes",
        prefill_only: false,
    },
    DeskAction {
        label: "Add Character Note...",
        command: "+note ",
        prefill_only: true,
    },
    DeskAction {
        label: "Disband Party (Leader)",
        command: "+party/disband",
        prefill_only: false,
    },
];

const QUARTERS_RELAY_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Quarters & Home Status",
        command: "+home",
        prefill_only: false,
    },
    DeskAction {
        label: "Guest List",
        command: "+guest",
        prefill_only: false,
    },
    DeskAction {
        label: "Control Billets (+seat/list)",
        command: "+seat/list",
        prefill_only: false,
    },
    DeskAction {
        label: "Current Focus Billet",
        command: "+focus",
        prefill_only: false,
    },
    DeskAction {
        label: "Release Focus Billet",
        command: "+focus/release",
        prefill_only: false,
    },
    DeskAction {
        label: "Corridor Relay Status",
        command: "+relay",
        prefill_only: false,
    },
    DeskAction {
        label: "Relay Outbox",
        command: "+relay/outbox",
        prefill_only: false,
    },
    DeskAction {
        label: "Relay Delivery Receipts",
        command: "+relay/receipts",
        prefill_only: false,
    },
];

const TRAVEL_COMMAND_ACTIONS: [DeskAction; 9] = [
    DeskAction {
        label: "Atlas Travel Status",
        command: "+travel/status",
        prefill_only: false,
    },
    DeskAction {
        label: "Cancel Travel Route",
        command: "+travel/cancel",
        prefill_only: false,
    },
    DeskAction {
        label: "Checkpoint Stakeout Status",
        command: "+stakeout",
        prefill_only: false,
    },
    DeskAction {
        label: "End Stakeout",
        command: "+stakeout/end",
        prefill_only: false,
    },
    DeskAction {
        label: "Intercept Status",
        command: "+intercept",
        prefill_only: false,
    },
    DeskAction {
        label: "Release Intercept",
        command: "+intercept/release",
        prefill_only: false,
    },
    DeskAction {
        label: "Standing Orders",
        command: "+orders",
        prefill_only: false,
    },
    DeskAction {
        label: "Acknowledge Orders",
        command: "+orders/ack",
        prefill_only: false,
    },
    DeskAction {
        label: "Accept / Activate Seat...",
        command: "+seat/accept ",
        prefill_only: true,
    },
];

const FOUNDRY_MUSTER_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Relay Pair Foundry",
        command: "+relaypair",
        prefill_only: false,
    },
    DeskAction {
        label: "Foundry Stock",
        command: "+relaypair/stock",
        prefill_only: false,
    },
    DeskAction {
        label: "Discover Relay Pairs",
        command: "+relaypair/discover",
        prefill_only: false,
    },
    DeskAction {
        label: "Mobile Relay Fleet",
        command: "+relayfleet",
        prefill_only: false,
    },
    DeskAction {
        label: "Fund Relay Fleet",
        command: "+relayfleet/fund",
        prefill_only: false,
    },
    DeskAction {
        label: "Consent Fleet Charter",
        command: "+relayfleet/consent yes",
        prefill_only: false,
    },
    DeskAction {
        label: "Operation Muster Roster",
        command: "+muster",
        prefill_only: false,
    },
    DeskAction {
        label: "Lock Operation Muster",
        command: "+muster/lock",
        prefill_only: false,
    },
];

const FIELD_RIGS_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Tactical Field Status",
        command: "+field",
        prefill_only: false,
    },
    DeskAction {
        label: "Set Field Fire ROE...",
        command: "+field/fire ",
        prefill_only: true,
    },
    DeskAction {
        label: "Mark Field Contact...",
        command: "+field/mark ",
        prefill_only: true,
    },
    DeskAction {
        label: "Clear Field Mark...",
        command: "+field/void ",
        prefill_only: true,
    },
    DeskAction {
        label: "Dray-P Rig Bay Status",
        command: "+tv/bay",
        prefill_only: false,
    },
    DeskAction {
        label: "Inspect Rig Leases",
        command: "+tv/lease",
        prefill_only: false,
    },
    DeskAction {
        label: "Toggle Rig Telemetry Quiet",
        command: "+tv/quiet",
        prefill_only: false,
    },
];

/// Outcome of handling a key inside [`SquadDeskState`].
#[derive(Debug, Default)]
pub struct SquadDeskOutcome {
    pub consumed: bool,
    pub redraw: bool,
    pub commands: Vec<String>,
    pub silent_queries: Vec<String>,
    pub prefill_input: Option<String>,
}

/// Interactive Squad & Operations Desk modal state (Waves P, Q, S, U, V).
#[derive(Clone, Debug, Default)]
pub struct SquadDeskState {
    pub open: bool,
    pub tab: SquadDeskTab,
    pub cursor: usize,
    pub log_scroll: usize,
    pub log_lines: VecDeque<String>,
}

impl SquadDeskState {
    /// Open the Squad & Operations Desk on `tab` and return initial silent hydration queries.
    pub fn open_on(&mut self, tab: SquadDeskTab) -> Vec<String> {
        self.open = true;
        self.tab = tab;
        self.cursor = 0;
        self.log_scroll = 0;
        self.tab
            .refresh_queries()
            .iter()
            .map(|s| (*s).to_string())
            .collect()
    }

    pub fn close(&mut self) {
        self.open = false;
    }

    /// Capture incoming `OutputEvent::Sys` lines into the desk's scrollable live output pane.
    pub fn observe_sys_line(&mut self, raw: &str) {
        if !self.open {
            return;
        }
        for part in raw.lines() {
            let line = sanitize(part).trim().to_string();
            if line.is_empty() {
                continue;
            }
            if self.log_lines.len() >= LOG_CAP {
                self.log_lines.pop_front();
            }
            self.log_lines.push_back(line);
        }
    }

    #[must_use]
    pub fn current_actions(&self) -> &'static [DeskAction] {
        match self.tab {
            SquadDeskTab::Party => &PARTY_ACTIONS,
            SquadDeskTab::LogLaw => &LOG_LAW_ACTIONS,
            SquadDeskTab::QuartersRelay => &QUARTERS_RELAY_ACTIONS,
            SquadDeskTab::TravelCommand => &TRAVEL_COMMAND_ACTIONS,
            SquadDeskTab::FoundryMuster => &FOUNDRY_MUSTER_ACTIONS,
            SquadDeskTab::FieldRigs => &FIELD_RIGS_ACTIONS,
        }
    }

    /// Handle a key while the Squad & Operations Desk is open.
    pub fn handle_key(&mut self, key: Key) -> SquadDeskOutcome {
        let mut out = SquadDeskOutcome {
            consumed: true,
            redraw: true,
            ..Default::default()
        };
        let actions = self.current_actions();
        match key {
            Key::Esc | Key::Char('q') => {
                self.open = false;
            }
            Key::Tab | Key::Right | Key::Char('l') => {
                self.tab = self.tab.next();
                self.cursor = 0;
                self.log_scroll = 0;
                out.silent_queries = self
                    .tab
                    .refresh_queries()
                    .iter()
                    .map(|s| (*s).to_string())
                    .collect();
            }
            Key::BackTab | Key::Left | Key::Char('h') => {
                self.tab = self.tab.prev();
                self.cursor = 0;
                self.log_scroll = 0;
                out.silent_queries = self
                    .tab
                    .refresh_queries()
                    .iter()
                    .map(|s| (*s).to_string())
                    .collect();
            }
            Key::Char(d @ '1'..='6') => {
                let idx = usize::from(d as u8 - b'1');
                if let Some(&t) = SquadDeskTab::ALL.get(idx) {
                    self.tab = t;
                    self.cursor = 0;
                    self.log_scroll = 0;
                    out.silent_queries = self
                        .tab
                        .refresh_queries()
                        .iter()
                        .map(|s| (*s).to_string())
                        .collect();
                }
            }
            Key::Up | Key::Char('k') => {
                self.cursor = self.cursor.saturating_sub(1);
            }
            Key::Down | Key::Char('j') => {
                if !actions.is_empty() {
                    self.cursor = (self.cursor + 1).min(actions.len() - 1);
                }
            }
            Key::PgUp => {
                self.log_scroll = self.log_scroll.saturating_add(5).min(self.log_lines.len());
            }
            Key::PgDn => {
                self.log_scroll = self.log_scroll.saturating_sub(5);
            }
            Key::Char('r' | 'R') => {
                self.log_lines.clear();
                self.log_scroll = 0;
                out.silent_queries = self
                    .tab
                    .refresh_queries()
                    .iter()
                    .map(|s| (*s).to_string())
                    .collect();
            }
            Key::Enter => {
                if let Some(act) = actions.get(self.cursor) {
                    if act.prefill_only {
                        out.prefill_input = Some(act.command.to_string());
                        self.open = false;
                    } else {
                        out.commands.push(act.command.to_string());
                    }
                }
            }
            _ => {}
        }
        out
    }

    /// Draw the centered Squad & Operations Desk modal.
    pub fn draw(&self, frame: &mut Frame<'_>, area: Rect) {
        if !self.open || area.width < 52 || area.height < 16 {
            return;
        }
        let w = area.width.min(100);
        let h = area.height.min(28);
        let popup = Rect {
            x: area.x + (area.width.saturating_sub(w)) / 2,
            y: area.y + (area.height.saturating_sub(h)) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, popup);

        let mut title_spans = vec![Span::raw(" Squad & Ops: ")];
        for (i, t) in SquadDeskTab::ALL.iter().enumerate() {
            let lbl = format!("{}:{} ", i + 1, t.label());
            if *t == self.tab {
                title_spans.push(Span::styled(
                    lbl,
                    Style::default()
                        .fg(Color::Black)
                        .bg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ));
            } else {
                title_spans.push(Span::styled(lbl, Style::default().fg(Color::DarkGray)));
            }
        }
        let block = Block::default()
            .borders(Borders::ALL)
            .border_style(Style::default().fg(Color::Yellow))
            .title(Line::from(title_spans));
        let inner = block.inner(popup);
        frame.render_widget(block, popup);

        let [top_area, log_area, footer_area] = Layout::vertical([
            Constraint::Length(11.min(inner.height.saturating_sub(4))),
            Constraint::Min(3),
            Constraint::Length(1),
        ])
        .areas(inner);

        let actions = self.current_actions();
        let mut act_lines = Vec::with_capacity(actions.len() + 1);
        act_lines.push(Line::from(Span::styled(
            format!(
                " {} — Select an action and press Enter (r: refresh tab)",
                self.tab.label()
            ),
            Style::default()
                .fg(Color::Cyan)
                .add_modifier(Modifier::BOLD),
        )));
        for (idx, act) in actions.iter().enumerate() {
            let sel = idx == self.cursor;
            let mark = if sel { "> " } else { "  " };
            let st = if sel {
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(Color::White)
            };
            let suffix = if act.prefill_only {
                format!(" [composer: {}]", act.command.trim())
            } else {
                format!(" ({})", act.command)
            };
            act_lines.push(Line::from(Span::styled(
                format!("{mark}{:<32}{suffix}", act.label),
                st,
            )));
        }
        frame.render_widget(Paragraph::new(act_lines), top_area);

        let log_block = Block::default()
            .borders(Borders::TOP)
            .border_style(Style::default().fg(Color::DarkGray))
            .title(format!(
                " Operations Feed ({} lines | PgUp/PgDn scroll) ",
                self.log_lines.len()
            ));
        let log_inner = log_block.inner(log_area);
        frame.render_widget(log_block, log_area);

        let log_h = usize::from(log_inner.height);
        let total = self.log_lines.len();
        let end = total.saturating_sub(self.log_scroll);
        let start = end.saturating_sub(log_h);
        let log_rows: Vec<Line<'static>> = if total == 0 {
            vec![Line::from(Span::styled(
                "Awaiting server output (press r to refresh)...",
                Style::default().fg(Color::DarkGray),
            ))]
        } else {
            self.log_lines
                .iter()
                .skip(start)
                .take(log_h)
                .map(|l| Line::from(Span::styled(l.clone(), Style::default().fg(Color::Gray))))
                .collect()
        };
        frame.render_widget(Paragraph::new(log_rows), log_inner);

        frame.render_widget(
            Paragraph::new(Line::from(Span::styled(
                "1-6 / Tab: switch tab  Up/Down: select  Enter: run/prefill  r: refresh  PgUp/PgDn: scroll  Esc: close",
                Style::default().fg(Color::Cyan),
            ))),
            footer_area,
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn squad_desk_tabs_hydrate_and_prefill_parameterized_verbs() {
        let mut desk = SquadDeskState::default();
        let q = desk.open_on(SquadDeskTab::Party);
        assert!(desk.open);
        assert_eq!(q, vec!["+party"]);

        // Down to "Create Squadron..." (prefill_only = true)
        let _ = desk.handle_key(Key::Down);
        let out = desk.handle_key(Key::Enter);
        assert_eq!(out.prefill_input.as_deref(), Some("+party/create "));
        assert!(!desk.open);

        let q2 = desk.open_on(SquadDeskTab::FieldRigs);
        assert_eq!(q2, vec!["+field", "+tv/bay"]);
        let out2 = desk.handle_key(Key::Enter);
        assert_eq!(out2.commands, vec!["+field"]);
    }
}
