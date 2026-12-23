//! **World Affairs Desk Modal** (Waves O, R, T & W parity for the SSH TUI).
//!
//! Provides a tabbed, Kitty-safe modal (`F12` or Command Palette) covering:
//! - Factions & Standing (`+factions`, `+standing`)
//! - Progress Clocks, Territory & Chronicle (`+clocks`, `+territory`, `+chronicle`)
//! - Compliance, Legal Record, End-User Registry & Support Tickets (`+record`, `+impounded`, `+enduser`, `+debts`, `+jobs`, `+request`)
//! - Scene, Timestop, Recap Archive & Informant Intel (`+scene`, `+timestop/who`, `+recap`, `+intel`, `+npc/relationship`, `+npc/lore`)
//! - Worldgen Site Proposal Studio (`+build`, `+build/status`, `+build/show`, `+build/place`, `+build/go`, `+build/withdraw`)

use std::collections::VecDeque;

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};

use super::backend::sanitize_control_sequences as sanitize;
use super::keys::Key;
use super::render::wrap_spans;

/// More rows than a page of an archive takes (four chunks of 16 KiB, some 500 events), so an answer
/// that was asked for stays whole.
const LOG_CAP: usize = 2_000;

/// The width of this desk, with the border.
const DESK_WIDTH: u16 = 96;

/// Keep a server's line for the pane of this desk or of the Squad desk, which is wider. It stays as
/// it came, and one that is longer than the pane goes on in the next row.
pub(super) fn keep_server_line(log: &mut VecDeque<String>, raw: &str) {
    for part in raw.lines() {
        let line = sanitize(part).trim_end().to_string();
        if line.is_empty() {
            continue;
        }
        for row in wrap_spans(&[Span::raw(line)], usize::from(DESK_WIDTH) - 2) {
            if log.len() >= LOG_CAP {
                log.pop_front();
            }
            log.push_back(row.iter().map(|span| span.content.as_ref()).collect());
        }
    }
}

/// Active tab inside [`WorldDeskState`].
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum WorldDeskTab {
    #[default]
    Factions,
    Territory,
    Compliance,
    SceneIntel,
    SiteStudio,
}

impl WorldDeskTab {
    pub const ALL: [Self; 5] = [
        Self::Factions,
        Self::Territory,
        Self::Compliance,
        Self::SceneIntel,
        Self::SiteStudio,
    ];

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::Factions => "Factions",
            Self::Territory => "Clocks & Map",
            Self::Compliance => "Compliance",
            Self::SceneIntel => "Scene & Intel",
            Self::SiteStudio => "Site Studio",
        }
    }

    #[must_use]
    pub const fn next(self) -> Self {
        match self {
            Self::Factions => Self::Territory,
            Self::Territory => Self::Compliance,
            Self::Compliance => Self::SceneIntel,
            Self::SceneIntel => Self::SiteStudio,
            Self::SiteStudio => Self::Factions,
        }
    }

    #[must_use]
    pub const fn prev(self) -> Self {
        match self {
            Self::Factions => Self::SiteStudio,
            Self::Territory => Self::Factions,
            Self::Compliance => Self::Territory,
            Self::SceneIntel => Self::Compliance,
            Self::SiteStudio => Self::SceneIntel,
        }
    }

    /// Silent background hydration queries run when entering this tab (Wave A). What is only read
    /// (clocks, chronicle, legal record, recap) waits for its row (53c Q-53-30).
    #[must_use]
    pub const fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::Factions => &["+factions", "+standing"],
            Self::Territory => &["+territory"],
            Self::Compliance => &["+enduser", "+debts", "+jobs"],
            Self::SceneIntel => &["+scene", "+timestop/who", "+intel"],
            Self::SiteStudio => &["+build", "+build/status"],
        }
    }
}

/// Interactive action entry inside a World Affairs Desk tab.
#[derive(Clone, Copy, Debug)]
pub struct DeskAction {
    pub label: &'static str,
    pub command: &'static str,
    pub prefill_only: bool,
    /// When true, pressing Enter once arms the row and a second Enter executes it.
    pub confirm_required: bool,
}

const FACTION_ACTIONS: [DeskAction; 4] = [
    DeskAction {
        label: "List All Factions",
        command: "+factions",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Check My Standing",
        command: "+standing",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Specific Faction...",
        command: "+faction ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Read Corridor Chronicle",
        command: "+chronicle",
        prefill_only: false,
        confirm_required: false,
    },
];

const TERRITORY_ACTIONS: [DeskAction; 4] = [
    DeskAction {
        label: "Refresh Progress Clocks",
        command: "+clocks",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Territory & Isidis Status",
        command: "+territory",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Corridor Chronicle",
        command: "+chronicle",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Check Faction Standing",
        command: "+standing",
        prefill_only: false,
        confirm_required: false,
    },
];

const COMPLIANCE_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Legal Record & Impounds",
        command: "+record",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Support Tickets & Requests",
        command: "+jobs",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "End-User Registry Status",
        command: "+enduser",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Apply for End-User Clearance",
        command: "+enduser/apply go",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Inspect Arrears & Debts",
        command: "+debts",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Pay Outstanding Debt...",
        command: "+debts/pay ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Open Support Ticket...",
        command: "+request ",
        prefill_only: true,
        confirm_required: false,
    },
];

const SCENE_INTEL_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Current Scene Status",
        command: "+scene",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Timestop Status & Roster",
        command: "+timestop/who",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Recent Scene Recap",
        command: "+recap",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Recap Archive",
        command: "+recap/archive",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Informant Intel Briefings",
        command: "+intel",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Clear Intel Briefings",
        command: "+intel/clear",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Contact Relationship...",
        command: "+npc/relationship ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Contact Lore...",
        command: "+npc/lore ",
        prefill_only: true,
        confirm_required: false,
    },
];

const SITE_STUDIO_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "List Site Proposals",
        command: "+build",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Proposal Status",
        command: "+build/status",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Active Proposal",
        command: "+build/show",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Start New Site Proposal...",
        command: "+build/place ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Answer Proposal Prompt...",
        command: "+build/answer ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Submit Proposal (+build/go)...",
        command: "+build/go ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Withdraw Proposal...",
        command: "+build/withdraw ",
        prefill_only: true,
        confirm_required: false,
    },
];

/// Result of handling a key inside [`WorldDeskState`].
#[derive(Debug, Default)]
pub struct WorldDeskOutcome {
    pub consumed: bool,
    pub redraw: bool,
    pub commands: Vec<String>,
    pub silent_queries: Vec<String>,
    pub prefill_input: Option<String>,
}

/// Interactive World Affairs Desk modal state (Waves O, R, T, W).
#[derive(Clone, Debug, Default)]
pub struct WorldDeskState {
    pub open: bool,
    pub tab: WorldDeskTab,
    pub cursor: usize,
    /// Armed action row awaiting a second Enter confirmation.
    pub armed_idx: Option<usize>,
    pub log_scroll: usize,
    pub log_lines: VecDeque<String>,
}

impl WorldDeskState {
    /// Open the World Affairs Desk on `tab` and return initial silent hydration queries.
    pub fn open_on(&mut self, tab: WorldDeskTab) -> Vec<String> {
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

    /// Keep incoming `OutputEvent::Sys` lines while the desk is open: its scrollable briefing pane
    /// shows them as they came.
    pub fn observe_sys_line(&mut self, raw: &str) {
        if self.open {
            keep_server_line(&mut self.log_lines, raw);
        }
    }

    #[must_use]
    pub fn current_actions(&self) -> &'static [DeskAction] {
        match self.tab {
            WorldDeskTab::Factions => &FACTION_ACTIONS,
            WorldDeskTab::Territory => &TERRITORY_ACTIONS,
            WorldDeskTab::Compliance => &COMPLIANCE_ACTIONS,
            WorldDeskTab::SceneIntel => &SCENE_INTEL_ACTIONS,
            WorldDeskTab::SiteStudio => &SITE_STUDIO_ACTIONS,
        }
    }

    /// Handle a key while the World Affairs Desk is open.
    pub fn handle_key(&mut self, key: Key) -> WorldDeskOutcome {
        let mut out = WorldDeskOutcome {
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
            Key::Char(d @ '1'..='5') => {
                let idx = usize::from(d as u8 - b'1');
                if let Some(&t) = WorldDeskTab::ALL.get(idx) {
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
                            // Without its `go` such a command states the price and does nothing:
                            // the player reads that before the second press (Q-53-7).
                            if let Some(preview) = act.command.strip_suffix(" go") {
                                out.commands.push(preview.to_string());
                            }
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

    /// Render the centered World Affairs Desk modal.
    pub fn draw(&self, frame: &mut Frame<'_>, area: Rect) {
        if !self.open || area.width < 4 || area.height < 3 {
            return;
        }
        if area.width < 48 || area.height < 16 {
            frame.render_widget(Clear, area);
            let block = Block::default()
                .borders(Borders::ALL)
                .border_style(Style::default().fg(Color::Cyan))
                .title(format!(" World Affairs: {} ", self.tab.label()));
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
        let w = area.width.min(DESK_WIDTH);
        let h = area.height.min(28);
        let popup = Rect {
            x: area.x + (area.width.saturating_sub(w)) / 2,
            y: area.y + (area.height.saturating_sub(h)) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, popup);

        let mut title_spans = vec![Span::raw(" World Affairs: ")];
        for (i, t) in WorldDeskTab::ALL.iter().enumerate() {
            let lbl = format!("{}:{} ", i + 1, t.label());
            if *t == self.tab {
                title_spans.push(Span::styled(
                    lbl,
                    Style::default()
                        .fg(Color::Black)
                        .bg(Color::Cyan)
                        .add_modifier(Modifier::BOLD),
                ));
            } else {
                title_spans.push(Span::styled(lbl, Style::default().fg(Color::DarkGray)));
            }
        }
        let block = Block::default()
            .borders(Borders::ALL)
            .border_style(Style::default().fg(Color::Cyan))
            .title(Line::from(title_spans));
        let inner = block.inner(popup);
        frame.render_widget(block, popup);

        let [top_area, log_area, footer_area] = Layout::vertical([
            Constraint::Length(10.min(inner.height.saturating_sub(4))),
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
                .fg(Color::Yellow)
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
                " Live Briefing ({} lines | PgUp/PgDn scroll) ",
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
                "Awaiting server briefing (press r to refresh)...",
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
            "1-5 / Tab: switch tab  Up/Down: select  Enter: run/prefill  r: refresh  PgUp/PgDn: scroll  Esc: close"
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
    fn world_desk_tabs_hydrate_and_dispatch_actions() {
        let mut desk = WorldDeskState::default();
        let q = desk.open_on(WorldDeskTab::Factions);
        assert!(desk.open);
        assert_eq!(q, vec!["+factions", "+standing"]);

        desk.observe_sys_line("Standing with Ceres Co-op: Trusted");
        assert_eq!(desk.log_lines.len(), 1);

        let tab_out = desk.handle_key(Key::Tab);
        assert_eq!(desk.tab, WorldDeskTab::Territory);
        assert_eq!(tab_out.silent_queries, ["+territory"]);

        let run_out = desk.handle_key(Key::Enter);
        assert_eq!(run_out.commands, vec!["+clocks"]);

        let _ = desk.handle_key(Key::Char('5'));
        assert_eq!(desk.tab, WorldDeskTab::SiteStudio);
        let _ = desk.handle_key(Key::Esc);
        assert!(!desk.open);
    }

    /// 53c Q-53-30: what is only read is asked for by a row, and its answer hides nothing.
    #[test]
    fn what_is_only_read_waits_for_its_row() {
        for read in [
            "+clocks",
            "+chronicle",
            "+record",
            "+recap",
            "+recap/archive",
            "+npc/relationship ",
            "+npc/lore ",
        ] {
            let mut rows = 0;
            for &tab in &WorldDeskTab::ALL {
                assert!(
                    !tab.refresh_queries().contains(&read),
                    "{tab:?} asks {read}"
                );
                let mut desk = WorldDeskState::default();
                let _ = desk.open_on(tab);
                rows += desk
                    .current_actions()
                    .iter()
                    .filter(|act| act.command == read)
                    .count();
            }
            assert!(rows > 0, "{read} has no row");
            assert!(!super::super::chat_offers::is_background_ui_query(read));
        }

        // The answer shows as it came: indented, and whole when it is longer than the pane.
        let mut desk = WorldDeskState::default();
        let _ = desk.open_on(WorldDeskTab::Territory);
        let event = format!(
            "  The Freeport convoy {}. [Kira]",
            "broke the embargo ".repeat(8)
        );
        desk.observe_sys_line(&format!("Previously, in the chronicle:\n{event}"));
        assert_eq!(desk.log_lines[0], "Previously, in the chronicle:");
        assert!(desk.log_lines[1].starts_with("  The Freeport convoy"));
        assert!(desk.log_lines.len() > 2);
        let whole: Vec<&str> = desk.log_lines.iter().skip(1).map(String::as_str).collect();
        assert_eq!(whole.join(" "), event);

        // And so does a whole page of an archive.
        let page: Vec<String> = (1..=500)
            .map(|n| format!("  Event {n}: {}", "a long tale ".repeat(8).trim_end()))
            .collect();
        desk.log_lines.clear();
        for line in &page {
            desk.observe_sys_line(line);
        }
        let shown: Vec<&str> = desk.log_lines.iter().map(String::as_str).collect();
        assert!(shown.len() > page.len(), "the lines are longer than a row");
        assert_eq!(shown.join(" "), page.join(" "));
    }

    /// A place that the player scrolled back to holds only until the next command.
    #[test]
    fn the_answer_to_a_row_shows_after_reading_back() {
        // A row that is sent at once, and one whose first press asks for the price.
        for (tab, row) in [(WorldDeskTab::SceneIntel, 3), (WorldDeskTab::Compliance, 3)] {
            let mut desk = WorldDeskState::default();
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
    fn t10_no_refresh_or_single_enter_mutates_and_small_terminal_draws() {
        const READ_ONLY_ALLOWLIST: &[&str] = &[
            "+factions",
            "+standing",
            "+chronicle",
            "+clocks",
            "+territory",
            "+record",
            "+jobs",
            "+enduser",
            "+debts",
            "+scene",
            "+timestop/who",
            "+recap",
            "+recap/archive",
            "+intel",
            "+build",
            "+build/status",
            "+build/show",
        ];
        for &tab in &WorldDeskTab::ALL {
            for &q in tab.refresh_queries() {
                assert!(
                    READ_ONLY_ALLOWLIST.contains(&q),
                    "WorldDeskTab::{tab:?} refresh query `{q}` must be read-only"
                );
            }
            let mut desk = WorldDeskState::default();
            let _ = desk.open_on(tab);
            let count = desk.current_actions().len();
            for row in 0..count {
                desk.open = true;
                desk.tab = tab;
                desk.cursor = row;
                desk.armed_idx = None;
                let act = desk.current_actions()[row];
                let out = desk.handle_key(Key::Enter);
                // B-370: what needs a `go` states its price on the first Enter.
                let preview = act.command.strip_suffix(" go");
                for cmd in out.commands.iter().filter(|c| Some(c.as_str()) != preview) {
                    assert!(
                        READ_ONLY_ALLOWLIST.contains(&cmd.as_str()),
                        "WorldDeskTab::{tab:?} row `{}` single Enter emitted mutating `{cmd}`",
                        act.label
                    );
                }
                if act.confirm_required {
                    assert_eq!(
                        out.commands.iter().map(String::as_str).collect::<Vec<_>>(),
                        preview.into_iter().collect::<Vec<_>>(),
                        "1st Enter must only arm `{}`",
                        act.command
                    );
                    assert_eq!(desk.armed_idx, Some(row));
                    // Moving or pressing another key disarms
                    let _ = desk.handle_key(Key::PgDn);
                    assert_eq!(desk.armed_idx, None);
                    // Re-arm and confirm on 2nd consecutive Enter
                    let _ = desk.handle_key(Key::Enter);
                    let out2 = desk.handle_key(Key::Enter);
                    assert_eq!(out2.commands, vec![act.command.to_string()]);
                }
            }
        }
        // B-370: the first Enter shows the fee, and only the second registers.
        let mut desk = WorldDeskState::default();
        let _ = desk.open_on(WorldDeskTab::Compliance);
        for _ in 0..3 {
            let _ = desk.handle_key(Key::Down);
        }
        assert_eq!(desk.handle_key(Key::Enter).commands, ["+enduser/apply"]);
        assert_eq!(desk.handle_key(Key::Enter).commands, ["+enduser/apply go"]);
        // B-99: hidden `x` key on SceneIntel must NOT send +intel/clear
        let mut desk = WorldDeskState::default();
        let _ = desk.open_on(WorldDeskTab::SceneIntel);
        let x_out = desk.handle_key(Key::Char('x'));
        assert!(x_out.commands.is_empty());

        // B-145: short terminal still renders a visible close hint
        let backend = ratatui::backend::TestBackend::new(30, 8);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal
            .draw(|f| desk.draw(f, f.area()))
            .expect("draw tiny world desk");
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
