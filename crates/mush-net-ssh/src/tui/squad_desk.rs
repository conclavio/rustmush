//! **Squad & Operations Desk Modal** (Waves P, Q, S, U & V parity for the SSH TUI).
//!
//! Provides a tabbed, Kitty-safe modal (`Ctrl+B` or Command Palette) covering:
//! - Party & Squadron (`+party`, `+party/create`, `+party/invite`, `+party/accept`, `+party/leave`, `+party/role`)
//! - Hull Black Box, Customs Law & Character Notes (`+hull/box`, `+law`, `+law/report`, `+notes`, `+note`)
//! - Quarters, Guests, Control Billets & Corridor Relay (`+home`, `+guest`, `+seat/list`, `+focus`, `+relay`, `+relay/outbox`, `+relay/receipts`)
//! - Atlas Travel, Checkpoint Stakeout & Command Orders (`+travel/status`, `+stakeout`, `+intercept`, `+orders`, `+orders/ack`, `+seat/activate`)
//! - Relay Foundry, Mobile Relay Fleet & Operation Muster (`+relaypair`, `+relayfleet`, `+muster`, `+muster/lock`)
//! - Tactical Field ROE & Dray-P Rig Bay (`+field`, `+field/fire`, `+field/mark`, `+field/void`, `+tv`, `+tv/lease`, `+tv/quiet`)

use std::collections::VecDeque;

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};

use super::keys::Key;
use super::world_desk::{DeskAction, keep_server_line};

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

    /// Silent background hydration queries run on tab entry (Wave A). What is only read (the law
    /// receipts, the notes, the black box, the relay receipts) waits for its row (53c Q-53-30).
    #[must_use]
    pub const fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::Party => &["+party"],
            Self::LogLaw => &[],
            Self::QuartersRelay => &["+home", "+guest", "+seat/list", "+relay"],
            Self::TravelCommand => &["+travel/status", "+stakeout", "+orders", "+seat/list"],
            Self::FoundryMuster => &["+relayfleet"],
            Self::FieldRigs => &["+field", "+tv"],
        }
    }
}

const PARTY_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Inspect Party Roster",
        command: "+party",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Create Squadron...",
        command: "+party/create ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Invite Pilot...",
        command: "+party/invite ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Accept Party Invite",
        command: "+party/accept",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Decline Party Invite",
        command: "+party/decline",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Set Member Role...",
        command: "+party/role ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Leave Party",
        command: "+party/leave",
        prefill_only: false,
        confirm_required: true,
    },
];

const LOG_LAW_ACTIONS: [DeskAction; 6] = [
    DeskAction {
        label: "Hull Black Box Log...",
        command: "+hull/box #",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Customs & Law Receipts",
        command: "+law",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "File Law Report...",
        command: "+law/report ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "List Character Notes",
        command: "+notes",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Add Character Note...",
        command: "+note ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Disband Party (Leader)",
        command: "+party/disband",
        prefill_only: false,
        confirm_required: true,
    },
];

const QUARTERS_RELAY_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Quarters & Home Status",
        command: "+home",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Guest List",
        command: "+guest",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Control Billets (+seat/list)",
        command: "+seat/list",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Current Focus Billet",
        command: "+focus",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Release Focus Billet",
        command: "+focus/release",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Corridor Relay Status",
        command: "+relay",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Relay Outbox",
        command: "+relay/outbox",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Relay Delivery Receipts",
        command: "+relay/receipts",
        prefill_only: false,
        confirm_required: false,
    },
];

const TRAVEL_COMMAND_ACTIONS: [DeskAction; 9] = [
    DeskAction {
        label: "Atlas Travel Status",
        command: "+travel/status",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Cancel Travel Route",
        command: "+travel/cancel",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Checkpoint Stakeout Status",
        command: "+stakeout",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "End Stakeout",
        command: "+stakeout/end",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Intercept Traveler...",
        command: "+intercept ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Release Intercept...",
        command: "+intercept/release ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Standing Orders",
        command: "+orders",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Acknowledge Order...",
        command: "+orders/ack ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Accept / Activate Seat...",
        command: "+seat/accept ",
        prefill_only: true,
        confirm_required: false,
    },
];

const FOUNDRY_MUSTER_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Open Relay Pair Foundry",
        command: "+relaypair",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Fabricate Relay Stock",
        command: "+relaypair/stock",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Discover Relay Pair...",
        command: "+relaypair/discover ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Mobile Relay Fleet",
        command: "+relayfleet",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Fund Relay Fleet (60,000 cr)",
        command: "+relayfleet/fund",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Consent Fleet Charter...",
        command: "+relayfleet/consent ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Operation Muster...",
        command: "+muster ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Lock Operation Muster...",
        command: "+muster/lock ",
        prefill_only: true,
        confirm_required: false,
    },
];

const FIELD_RIGS_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Tactical Field Status",
        command: "+field",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Order Unit to Fire...",
        command: "+field/fire ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Mark/Clear Field Contact...",
        command: "+field/mark ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Void Friendly-Fire Standing",
        command: "+field/void",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Rig Status",
        command: "+tv",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Rig Leases",
        command: "+tv/lease",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Toggle Rig Telemetry Quiet",
        command: "+tv/quiet",
        prefill_only: false,
        confirm_required: true,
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
    /// Armed action row awaiting a second Enter confirmation.
    pub armed_idx: Option<usize>,
    pub log_scroll: usize,
    pub log_lines: VecDeque<String>,
}

impl SquadDeskState {
    /// Open the Squad & Operations Desk on `tab` and return initial silent hydration queries.
    pub fn open_on(&mut self, tab: SquadDeskTab) -> Vec<String> {
        self.open = true;
        self.tab = tab;
        self.cursor = 0;
        self.armed_idx = None;
        self.log_scroll = 0;
        self.tab
            .refresh_queries()
            .iter()
            .map(|s| (*s).to_string())
            .collect()
    }

    pub fn close(&mut self) {
        self.open = false;
        self.armed_idx = None;
    }

    /// Capture incoming `OutputEvent::Sys` lines into the desk's scrollable live output pane.
    pub fn observe_sys_line(&mut self, raw: &str) {
        if self.open {
            keep_server_line(&mut self.log_lines, raw);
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
        if !matches!(key, Key::Enter) {
            self.armed_idx = None;
        }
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
                        self.armed_idx = None;
                        out.prefill_input = Some(act.command.to_string());
                        self.open = false;
                    } else if act.confirm_required {
                        if self.armed_idx == Some(self.cursor) {
                            self.armed_idx = None;
                            out.commands.push(act.command.to_string());
                        } else {
                            self.armed_idx = Some(self.cursor);
                        }
                    } else {
                        self.armed_idx = None;
                        out.commands.push(act.command.to_string());
                    }
                }
                // The answer goes on at the end of the log: show it, not the page that was read.
                if !out.commands.is_empty() {
                    self.log_scroll = 0;
                }
            }
            _ => {}
        }
        out
    }

    /// Draw the centered Squad & Operations Desk modal.
    pub fn draw(&self, frame: &mut Frame<'_>, area: Rect) {
        if !self.open || area.width < 4 || area.height < 3 {
            return;
        }
        if area.width < 52 || area.height < 16 {
            frame.render_widget(Clear, area);
            let block = Block::default()
                .borders(Borders::ALL)
                .border_style(Style::default().fg(Color::Yellow))
                .title(format!(" Squad & Ops: {} ", self.tab.label()));
            let inner = block.inner(area);
            frame.render_widget(block, area);
            frame.render_widget(
                Paragraph::new(Line::from(Span::styled(
                    "Esc: close — resize window to view",
                    Style::default().fg(Color::Yellow),
                )))
                .wrap(Wrap { trim: true }),
                inner,
            );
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
            let armed = self.armed_idx == Some(idx);
            let mark = if sel { "> " } else { "  " };
            let st = if armed {
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD)
            } else if sel {
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(Color::White)
            };
            let suffix = if armed {
                format!(" [Confirm: press Enter again for {}]", act.command)
            } else if act.prefill_only {
                format!(" [composer: {}]", act.command.trim())
            } else if act.confirm_required {
                format!(" ({} — confirm)", act.command)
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
                if self.tab.refresh_queries().is_empty() {
                    "Select an action and press Enter: the answer shows here."
                } else {
                    "Awaiting server output (press r to refresh)..."
                },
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

        let footer_text = if let Some(armed) = self.armed_idx.and_then(|i| actions.get(i)) {
            format!(
                "Press Enter again to run {} — any other key cancels",
                armed.command
            )
        } else {
            "1-6 / Tab: switch tab  Up/Down: select  Enter: run/prefill  r: refresh  PgUp/PgDn: scroll  Esc: close"
                .to_string()
        };
        let footer_color = if self.armed_idx.is_some() {
            Color::Yellow
        } else {
            Color::Cyan
        };
        frame.render_widget(
            Paragraph::new(Line::from(Span::styled(
                footer_text,
                Style::default().fg(footer_color),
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
        assert_eq!(q2, vec!["+field", "+tv"]);
        let out2 = desk.handle_key(Key::Enter);
        assert_eq!(out2.commands, vec!["+field"]);
    }

    /// 53c Q-53-30: what is only read is asked for by a row, and its answer hides nothing.
    #[test]
    fn what_is_only_read_waits_for_its_row() {
        let mut desk = SquadDeskState::default();
        assert!(desk.open_on(SquadDeskTab::LogLaw).is_empty());
        let rows = LOG_LAW_ACTIONS.iter().chain(&QUARTERS_RELAY_ACTIONS);
        let rows: Vec<&str> = rows.map(|act| act.command).collect();
        for read in [
            "+hull/box #",
            "+law",
            "+notes",
            "+relay/outbox",
            "+relay/receipts",
        ] {
            assert!(rows.contains(&read), "{read} has no row");
            for tab in SquadDeskTab::ALL {
                assert!(
                    !tab.refresh_queries().contains(&read),
                    "{tab:?} asks {read}"
                );
            }
            assert!(!super::super::chat_offers::is_background_ui_query(read));
        }

        let backend = ratatui::backend::TestBackend::new(100, 30);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal.draw(|f| desk.draw(f, f.area())).expect("draw");
        let screen = format!("{:?}", terminal.backend().buffer());
        assert!(
            screen.contains("press Enter: the answer shows here."),
            "{screen}"
        );
    }

    /// A place that the player scrolled back to holds only until the next command.
    #[test]
    fn the_answer_to_a_row_shows_after_reading_back() {
        // A row that is sent at once, and one that waits for a second press.
        for (tab, row) in [(SquadDeskTab::FieldRigs, 0), (SquadDeskTab::FieldRigs, 3)] {
            let mut desk = SquadDeskState::default();
            let _ = desk.open_on(tab);
            for n in 0..200 {
                desk.observe_sys_line(&format!("Event {n}"));
            }
            for _ in 0..30 {
                let _ = desk.handle_key(Key::PgUp);
            }
            desk.cursor = row;
            while desk.handle_key(Key::Enter).commands.is_empty() {
                assert!(desk.log_scroll > 0, "{tab:?}: nothing was asked yet");
            }
            desk.observe_sys_line("The answer");
            assert_eq!(desk.log_scroll, 0, "{tab:?} row {row}");
        }
    }

    #[test]
    fn t10_no_refresh_or_single_enter_mutates_and_field_rows_match_server() {
        const READ_ONLY_ALLOWLIST: &[&str] = &[
            "+party",
            "+law",
            "+notes",
            "+home",
            "+guest",
            "+seat/list",
            "+focus",
            "+relay",
            "+relay/outbox",
            "+relay/receipts",
            "+travel/status",
            "+stakeout",
            "+orders",
            "+relayfleet",
            "+field",
            "+tv",
            "+tv/lease",
        ];
        // B-140: verbs the server refuses without an argument (`tacsim::surface::hull::USAGE`,
        // `mush_atlas::travel_cmd::cmd_intercept`), and `+tv/bay`, which moves the player and
        // reads nothing. None may be sent bare.
        const NEVER_BARE: &[&str] = &["+hull/box", "+intercept", "+intercept/release", "+tv/bay"];
        for &tab in &SquadDeskTab::ALL {
            for &q in tab.refresh_queries() {
                assert!(
                    READ_ONLY_ALLOWLIST.contains(&q),
                    "SquadDeskTab::{tab:?} refresh query `{q}` must be read-only"
                );
                assert!(!NEVER_BARE.contains(&q), "{tab:?} asks a bare `{q}`");
            }
            let mut desk = SquadDeskState::default();
            let _ = desk.open_on(tab);
            let count = desk.current_actions().len();
            for row in 0..count {
                desk.open = true;
                desk.tab = tab;
                desk.cursor = row;
                desk.armed_idx = None;
                let act = desk.current_actions()[row];
                assert!(
                    act.prefill_only || !NEVER_BARE.contains(&act.command),
                    "`{}` sends a bare `{}`",
                    act.label,
                    act.command
                );
                assert!(
                    !act.command.contains("consent yes"),
                    "must never bake `yes` into consent action"
                );
                let out = desk.handle_key(Key::Enter);
                for cmd in &out.commands {
                    assert!(
                        READ_ONLY_ALLOWLIST.contains(&cmd.as_str()),
                        "SquadDeskTab::{tab:?} row `{}` single Enter emitted mutating `{cmd}`",
                        act.label
                    );
                }
                if act.confirm_required {
                    assert!(
                        out.commands.is_empty(),
                        "1st Enter must only arm `{}`",
                        act.command
                    );
                    let out2 = desk.handle_key(Key::Enter);
                    assert_eq!(out2.commands, vec![act.command.to_string()]);
                }
            }
        }
        // B-101: verify +field/void takes no arg and requires confirmation
        let mut desk = SquadDeskState::default();
        let _ = desk.open_on(SquadDeskTab::FieldRigs);
        let void_act = desk
            .current_actions()
            .iter()
            .find(|a| a.command.trim() == "+field/void")
            .expect("+field/void row");
        assert_eq!(void_act.command, "+field/void");
        assert!(!void_act.prefill_only);
        assert!(void_act.confirm_required);

        // B-145: short terminal still renders a visible close hint
        let backend = ratatui::backend::TestBackend::new(30, 8);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal
            .draw(|f| desk.draw(f, f.area()))
            .expect("draw tiny squad desk");
        let text: String = terminal
            .backend()
            .buffer()
            .content()
            .iter()
            .map(ratatui::buffer::Cell::symbol)
            .collect();
        assert!(
            text.contains("Esc"),
            "compact fallback must render Esc hint: {text}"
        );
    }
}
