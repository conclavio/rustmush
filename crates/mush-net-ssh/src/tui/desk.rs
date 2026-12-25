//! **What the World Affairs desk, the Squad desk and the Exchange desk share** (doc 53 units CL.40 and
//! CL.31): a window with tabs. A tab lists rows from the game's feeds first, then rows that send or
//! prepare a typed command. Below the list stand the details of the row under the cursor and the game's
//! answers.
//!
//! A tab says which sections it shows ([`DeskTab::shows`]), and the [`PortFeedStore`] asks for them. An
//! act of a row is offered from the gate that the server sent, and its command is made of the row's
//! number. **The words of an order, a note or a ticket are shown and never read.**

use std::borrow::Cow;
use std::collections::VecDeque;
use std::time::{Duration, Instant};

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};
use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;
use super::keys::Key;
use super::panels::PanelStore;
use super::port_feeds::{Gate, PortFeedStore, PortSections, Section, SectionView, section_lines};
use super::render::{clean, dim_span_owned, wrap_spans};
use super::void_offer::IC_RATE;

/// More rows than a page of an archive takes (four chunks of 16 KiB, some 500 events), so an answer
/// that was asked for stays whole.
const LOG_CAP: usize = 2_000;
/// The width of a desk, with the border. A terminal has 120 columns at least.
const DESK_WIDTH: u16 = 116;
/// The most rows of a desk.
const DESK_HEIGHT: u16 = 40;
/// The most rows of the game's last answers below the details of a row.
const ANSWER_ROWS: usize = 4;
/// Stands in place of an act that went out, until its list has been read again.
const SENT: &str = "Sent, waiting for the game.";
/// A key that is held down comes again sooner than this after the press. The usual keyboard settings wait
/// for 250 to 660 ms, and the rest is for the way here.
pub(super) const FIRST_REPEAT: Duration = Duration::from_secs(1);
/// From then on it comes some 30 times a second, and sooner than this.
const NEXT_REPEAT: Duration = Duration::from_millis(500);
/// How many seconds a first press waits for the second one, as on the web.
pub(super) const SECOND_PRESS_SECS: i64 = 8;
/// How far Page Up and Page Down go.
const PAGE: usize = 5;
/// In the title of the pane that they scroll.
const SCROLL: &str = " | PgUp/PgDn scroll";

/// **A key that may still be held down**, and until when its next press is taken for the same one. Not every
/// terminal says that a key repeats, or when it is let go.
#[derive(Clone, Debug, Default)]
pub(super) struct HeldKey(Option<Instant>);

impl HeldKey {
    pub(super) fn press(&mut self, now: Instant) {
        self.0 = now.checked_add(FIRST_REPEAT);
    }

    /// Whether the key that comes now is that press, still held down.
    pub(super) fn repeats(&mut self, now: Instant) -> bool {
        let held = self.0.is_some_and(|until| now < until);
        self.0 = now.checked_add(NEXT_REPEAT).filter(|_| held);
        held
    }

    pub(super) fn let_go(&mut self) {
        self.0 = None;
    }
}

/// Where the rows of a desk come from.
#[derive(Clone, Copy)]
pub struct DeskFeeds<'a> {
    pub port: &'a PortFeedStore,
    /// For `scenes` and `intel`, which are no port feeds.
    pub panels: &'a PanelStore,
    /// The void that is on offer now, which the player's next command ends.
    pub void_offer: Option<&'a Value>,
    /// The time, in Unix seconds.
    pub now: i64,
}

/// A row that sends or prepares a typed command.
#[derive(Clone, Copy, Debug)]
pub struct DeskAction {
    pub label: &'static str,
    pub command: &'static str,
    pub prefill_only: bool,
    /// When true, pressing Enter once arms the row and a second Enter executes it.
    pub confirm_required: bool,
}

/// What Enter does on a row from a feed.
#[derive(Clone, Debug, PartialEq)]
pub enum RowAct {
    /// Nothing: the row is only read.
    Read,
    /// Asks for all of this row. `id` is what [`DeskTab::shows`] gets then.
    Open { id: String, what: &'static str },
    /// Puts `line` in the input box, for the player to change and send. The desk closes.
    Fill {
        gate: Gate,
        act: &'static str,
        line: String,
    },
    /// The first press names what `command` does, and the second one sends it. A gate that is shut shows its
    /// reason instead. A command that ends in `go` goes out without it at the first press, and the game says its
    /// terms.
    Send {
        gate: Gate,
        act: String,
        command: String,
        /// What the act costs beside what `act` says, a line for each thing, or empty. It stands in the details, and
        /// the second press agrees to it too: with other terms it is a first press again.
        terms: String,
    },
    /// The same for a command whose terms stand in `act`: nothing goes out before the second press.
    Told {
        gate: Gate,
        act: String,
        command: String,
    },
}

/// What Enter sends, and all that the player was told of it.
#[derive(Clone, Debug, PartialEq)]
struct Press {
    command: String,
    does: String,
    terms: String,
}

/// A row from a feed.
pub struct FeedRow<'a> {
    /// What tells it from the other rows of the tab: the cursor stays on it when the list changes.
    pub key: String,
    pub label: String,
    /// The title of its details.
    pub title: String,
    pub act: RowAct,
    pub detail: Box<dyn Fn() -> Vec<Line<'static>> + 'a>,
}

/// One line of the list.
pub enum DeskLine<'a> {
    Heading(Cow<'static, str>),
    Note(Line<'static>),
    Row(FeedRow<'a>),
    Action(&'static DeskAction),
}

impl DeskLine<'_> {
    /// What tells a line that the cursor can stand on from the others.
    fn key(&self) -> Option<&str> {
        match self {
            DeskLine::Heading(_) | DeskLine::Note(_) => None,
            DeskLine::Row(row) => Some(&row.key),
            DeskLine::Action(action) => Some(action.command),
        }
    }

    /// What a second Enter on this line sends, when it takes two.
    fn asks_twice(&self) -> Option<Press> {
        let (command, does, terms) = match self {
            DeskLine::Row(FeedRow {
                act:
                    RowAct::Send {
                        gate: Gate::Open,
                        act,
                        command,
                        terms,
                    },
                ..
            }) => (command.clone(), act.clone(), terms.clone()),
            // Its terms stand in the act.
            DeskLine::Row(FeedRow {
                act:
                    RowAct::Told {
                        gate: Gate::Open,
                        act,
                        command,
                    },
                ..
            }) => (command.clone(), act.clone(), String::new()),
            DeskLine::Action(action) if action.confirm_required && !action.prefill_only => {
                (action.command.to_owned(), String::new(), String::new())
            }
            _ => return None,
        };
        Some(Press {
            command,
            does,
            terms,
        })
    }
}

/// The tabs of one desk.
pub trait DeskTab: Copy + std::fmt::Debug + Default + PartialEq + 'static {
    const ALL: &'static [Self];
    /// The title of the desk, and its name in the [`PortFeedStore`].
    const DESK: &'static str;
    const COLOR: Color;
    /// The title of the game's answers.
    const ANSWERS: &'static str;

    fn label(self) -> &'static str;

    fn actions(self) -> &'static [DeskAction];

    /// The sections that the tab shows, with those of the row that is `opened`.
    fn shows(self, opened: Option<&str>) -> Vec<PortSections>;

    /// The feeds beside the port feeds that it shows.
    fn panels(self) -> &'static [&'static str] {
        &[]
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>>;

    /// When the last row ran out that the tab still has as an open one.
    fn ran_out(self, _feeds: DeskFeeds<'_>) -> Option<i64> {
        None
    }
}

/// What a key or the opening of a desk asks of the app.
#[derive(Debug, Default)]
pub struct DeskOutcome {
    pub commands: Vec<String>,
    /// Sections to ask for again.
    pub refresh: Vec<PortSections>,
    /// Feeds beside the port feeds to ask for.
    pub panels: &'static [&'static str],
    pub prefill_input: Option<String>,
}

/// One desk.
#[derive(Clone, Debug, Default)]
pub struct DeskState<T> {
    pub open: bool,
    pub tab: T,
    /// Where the cursor stands among the lines that it can stand on, and on which.
    cursor: usize,
    at: Option<String>,
    /// What the list says when it has no such row, until the cursor moves.
    missing: Option<String>,
    /// The last [`DeskTab::ran_out`] that the desk has asked about.
    ran_out: Option<i64>,
    /// When to read the lists again after an act that lands a moment after its command.
    lands: Option<i64>,
    /// What a second Enter sends, and the second from which it is a first one again.
    armed: Option<(Press, i64)>,
    /// The lists of the tabs from which an act of a row went out, until they have been read again.
    sent: Vec<PortSections>,
    /// The Enter that asked a row of a feed for a second one, or sent its act.
    enter: HeldKey,
    /// The row that Enter has opened.
    opened: Option<String>,
    detail_scroll: usize,
    log_scroll: usize,
    log_lines: VecDeque<String>,
}

impl<T: DeskTab> DeskState<T> {
    pub fn open_on(&mut self, tab: T) -> DeskOutcome {
        self.open = true;
        self.enter_tab(tab)
    }

    /// Open on `tab` with the cursor on the row with this key, once the list has it. The text beside the
    /// key is for a list that comes without that row.
    pub fn open_on_row(&mut self, tab: T, row: Option<(String, String)>) -> DeskOutcome {
        let out = self.open_on(tab);
        (self.at, self.missing) = row.unzip();
        out
    }

    /// Open on `tab` as Enter on a row with this [`RowAct::Open`] would leave it.
    pub fn open_opened(&mut self, tab: T, id: Option<String>) -> DeskOutcome {
        let out = self.open_on(tab);
        self.opened = id;
        out
    }

    pub fn close(&mut self) {
        self.open = false;
        self.armed = None;
    }

    /// The port sections on the screen now, none while the desk is closed.
    #[must_use]
    pub fn shown(&self) -> Vec<PortSections> {
        if self.open {
            self.tab.shows(self.opened.as_deref())
        } else {
            Vec::new()
        }
    }

    /// **An act goes out once**: whether the lists of this tab have yet to be read after the last one. When that
    /// read fails nobody waits for it any more.
    fn waits(&self, feeds: DeskFeeds<'_>) -> bool {
        let shown = self.shown();
        self.sent.iter().any(|of| {
            of.sections.iter().any(|section| {
                shown.iter().any(|on| on.has(of.feed, section, &of.params))
                    && feeds.port.is_asking(of.feed, section, &of.params)
            })
        })
    }

    /// Drops a first press whose time is over, or whose row now says something else. True when the desk has to be
    /// painted again.
    pub fn disarm(&mut self, feeds: DeskFeeds<'_>) -> bool {
        let Some((press, until)) = &self.armed else {
            return false;
        };
        let lines = self.lines(feeds);
        let stops: Vec<&DeskLine<'_>> = lines.iter().filter(|line| line.key().is_some()).collect();
        let row = stops.get(self.cursor_in(&stops));
        let holds =
            feeds.now < *until && row.and_then(|row| row.asks_twice()).as_ref() == Some(press);
        if !holds {
            self.armed = None;
        }
        !holds
    }

    /// The sections to ask for again because the time of a row has passed. Each such time asks once,
    /// also where this clock and the server's differ.
    pub fn run_out(&mut self, feeds: DeskFeeds<'_>) -> Vec<PortSections> {
        let ran_out = self.open.then(|| self.tab.ran_out(feeds)).flatten();
        let landed = self.lands.take_if(|at| *at <= feeds.now).is_some();
        if ran_out <= self.ran_out && !landed {
            return Vec::new();
        }
        self.ran_out = self.ran_out.max(ran_out);
        self.shown()
    }

    /// Keep the game's lines while the desk is open: it shows them as they came and takes nothing from
    /// them. One that is longer than the pane goes on in the next row.
    pub fn append_lines(&mut self, raw: &str) {
        if !self.open {
            return;
        }
        for part in raw.lines() {
            let line = sanitize(part).trim_end().to_string();
            if line.is_empty() {
                continue;
            }
            for row in wrap_spans(&[Span::raw(line)], text_width()) {
                if self.log_lines.len() >= LOG_CAP {
                    self.log_lines.pop_front();
                }
                self.log_lines
                    .push_back(row.iter().map(|span| span.content.as_ref()).collect());
            }
        }
    }

    fn enter_tab(&mut self, tab: T) -> DeskOutcome {
        self.tab = tab;
        self.cursor = 0;
        self.at = None;
        self.missing = None;
        self.armed = None;
        self.opened = None;
        self.detail_scroll = 0;
        self.log_scroll = 0;
        self.ask()
    }

    /// What a tab asks for that is no port section: the store asks for those by itself.
    fn ask(&self) -> DeskOutcome {
        DeskOutcome {
            panels: self.tab.panels(),
            ..DeskOutcome::default()
        }
    }

    /// The tab `step` places on, around the end.
    fn tab_after(&self, step: usize) -> T {
        let at = T::ALL.iter().position(|tab| *tab == self.tab).unwrap_or(0);
        let next = (at + step) % T::ALL.len();
        T::ALL.get(next).copied().unwrap_or(self.tab)
    }

    fn lines<'a>(&self, feeds: DeskFeeds<'a>) -> Vec<DeskLine<'a>> {
        let mut lines = self.tab.lines(feeds, self.opened.as_deref());
        if !lines.is_empty() {
            lines.push(DeskLine::Note(Line::default()));
        }
        lines.extend(self.tab.actions().iter().map(DeskLine::Action));
        lines
    }

    /// Where the cursor stands among `stops`. A list that has changed under it does not move it to
    /// another row, as long as its own is there.
    fn cursor_in(&self, stops: &[&DeskLine<'_>]) -> usize {
        let Some(at) = self.at.as_deref() else {
            return self.cursor.min(stops.len().saturating_sub(1));
        };
        let is_own = |line: &&DeskLine<'_>| line.key() == Some(at);
        if stops.get(self.cursor).is_some_and(is_own) {
            return self.cursor;
        }
        stops
            .iter()
            .position(is_own)
            .unwrap_or_else(|| self.cursor.min(stops.len().saturating_sub(1)))
    }

    /// What to say while the row that the desk was opened on is not in the list, which has others. No
    /// row has the cursor then.
    fn missing_in(&self, stops: &[&DeskLine<'_>]) -> Option<&str> {
        let is_own = |line: &&DeskLine<'_>| line.key() == self.at.as_deref();
        let gone = !stops.is_empty() && !stops.iter().any(is_own);
        self.missing.as_deref().filter(|_| gone)
    }

    pub fn handle_key(&mut self, key: Key, feeds: DeskFeeds<'_>) -> DeskOutcome {
        // Every key but a second Enter disarms.
        let armed = self.armed.take();
        if self.is_held(&key, Instant::now()) {
            self.armed = armed;
            return DeskOutcome::default();
        }
        let armed = armed.and_then(|(press, until)| (feeds.now < until).then_some(press));
        self.sent.retain(|of| {
            let mut sections = of.sections.iter();
            sections.any(|section| feeds.port.is_asking(of.feed, section, &of.params))
        });
        match key {
            Key::Esc | Key::Char('q') => {
                self.close();
                DeskOutcome::default()
            }
            Key::Tab | Key::Right | Key::Char('l') => self.enter_tab(self.tab_after(1)),
            Key::BackTab | Key::Left | Key::Char('h') => {
                self.enter_tab(self.tab_after(T::ALL.len().saturating_sub(1)))
            }
            Key::Char(digit @ '1'..='9') => {
                match T::ALL.get(usize::from(digit as u8 - b'1')).copied() {
                    Some(tab) => self.enter_tab(tab),
                    None => DeskOutcome::default(),
                }
            }
            Key::Char('r' | 'R') => {
                self.log_lines.clear();
                self.log_scroll = 0;
                DeskOutcome {
                    refresh: self.shown(),
                    ..self.ask()
                }
            }
            Key::Enter | Key::Up | Key::Down | Key::Char('j' | 'k') | Key::PgUp | Key::PgDn => {
                self.row_key(key, armed, feeds)
            }
            _ => DeskOutcome::default(),
        }
    }

    /// **Whether this is the last Enter, still held down.** It is no second press. After an act the list is new, and
    /// the key would do what stands in its row now.
    fn is_held(&mut self, key: &Key, now: Instant) -> bool {
        if *key != Key::Enter {
            self.enter.let_go();
        }
        self.enter.repeats(now)
    }

    /// The key is let go, for a test whose clock is its own.
    #[cfg(test)]
    pub fn let_go(&mut self) {
        self.enter.let_go();
    }

    /// A key that needs the list.
    fn row_key(&mut self, key: Key, armed: Option<Press>, feeds: DeskFeeds<'_>) -> DeskOutcome {
        let lines = self.lines(feeds);
        let stops: Vec<&DeskLine<'_>> = lines.iter().filter(|line| line.key().is_some()).collect();
        let last = stops.len().saturating_sub(1);
        let nowhere = self.missing_in(&stops).is_some();
        // The first press goes to the first row or to the last.
        self.cursor = if nowhere {
            last
        } else {
            self.cursor_in(&stops)
        };
        let moves = match key {
            Key::Up | Key::Char('k') => {
                if !nowhere {
                    self.cursor = self.cursor.checked_sub(1).unwrap_or(last);
                }
                true
            }
            Key::Down | Key::Char('j') => {
                self.cursor = if self.cursor >= last {
                    0
                } else {
                    self.cursor + 1
                };
                true
            }
            _ => false,
        };
        if moves {
            self.detail_scroll = 0;
        }
        let line = stops.get(self.cursor).copied();
        let line = line.filter(|_| moves || !nowhere);
        // While there is no row, the desk still waits for the one that it was opened on.
        if let Some(key) = line.and_then(DeskLine::key) {
            if moves {
                self.missing = None;
            }
            self.at = Some(key.to_owned());
        }
        match (key, line) {
            (Key::PgUp, Some(DeskLine::Row(_))) => {
                self.detail_scroll = self.detail_scroll.saturating_sub(PAGE);
            }
            (Key::PgDn, Some(DeskLine::Row(row))) => {
                let end = self.detail(row, false).len().saturating_sub(1);
                self.detail_scroll = (self.detail_scroll + PAGE).min(end);
            }
            (Key::PgUp, _) => {
                self.log_scroll = (self.log_scroll + PAGE).min(self.log_lines.len());
            }
            (Key::PgDn, _) => self.log_scroll = self.log_scroll.saturating_sub(PAGE),
            (Key::Enter, Some(line)) => return self.press(line, armed, feeds),
            _ => {}
        }
        DeskOutcome::default()
    }

    /// Enter on `line`.
    fn press(
        &mut self,
        line: &DeskLine<'_>,
        armed: Option<Press>,
        feeds: DeskFeeds<'_>,
    ) -> DeskOutcome {
        let mut out = DeskOutcome::default();
        match line {
            DeskLine::Row(row) => match &row.act {
                RowAct::Open { id, .. } => {
                    self.opened = Some(id.clone());
                    self.detail_scroll = 0;
                    return out;
                }
                RowAct::Send { .. } | RowAct::Told { .. } if self.waits(feeds) => return out,
                RowAct::Fill {
                    gate: Gate::Open,
                    line,
                    ..
                } => return self.fill(line),
                RowAct::Read | RowAct::Fill { .. } | RowAct::Send { .. } | RowAct::Told { .. } => {}
            },
            DeskLine::Action(action) if action.prefill_only => return self.fill(action.command),
            DeskLine::Action(action) if !action.confirm_required => {
                out.commands.push(action.command.to_string());
                self.log_scroll = 0;
                return out;
            }
            DeskLine::Action(_) | DeskLine::Heading(_) | DeskLine::Note(_) => {}
        }
        let Some(press) = line.asks_twice() else {
            return out;
        };
        if armed.as_ref() == Some(&press) {
            // No hint tells that the loans of a rig are there.
            if press.command.ends_with("/permissions go") {
                self.lands = Some(feeds.now.saturating_add(2));
            }
            out.commands.push(press.command);
            out.refresh = self.shown();
            if matches!(line, DeskLine::Row(_)) {
                self.sent.extend(self.shown());
            }
            out.panels = self.tab.panels();
        } else {
            // Without its `go` such a command states the price and does nothing: the player reads that
            // before the second press (Q-53-7).
            let told = matches!(line, DeskLine::Row(row) if matches!(row.act, RowAct::Told { .. }));
            let asks = press.command.strip_suffix(" go").filter(|_| !told);
            out.commands.extend(asks.map(str::to_owned));
            self.armed = Some((press, feeds.now.saturating_add(SECOND_PRESS_SECS)));
        }
        if matches!(line, DeskLine::Row(_)) {
            self.enter.press(Instant::now());
        }
        // The answer goes on at the end of the log: show it, not the page that was read.
        if !out.commands.is_empty() {
            self.log_scroll = 0;
        }
        out
    }

    fn fill(&mut self, line: &str) -> DeskOutcome {
        self.close();
        DeskOutcome {
            prefill_input: Some(line.to_owned()),
            ..DeskOutcome::default()
        }
    }

    /// The details of a row, with what Enter does on it first. While the desk `waits` it does nothing.
    fn detail(&self, row: &FeedRow<'_>, waits: bool) -> Vec<Line<'static>> {
        let enter = match &row.act {
            RowAct::Send {
                gate: Gate::Open,
                act,
                ..
            }
            | RowAct::Told {
                gate: Gate::Open,
                act,
                ..
            } if waits => Gate::Shut(SENT.to_owned()).line("Enter", act),
            RowAct::Open { id, what } if self.opened.as_ref() != Some(id) => {
                Gate::Open.line("Enter", what)
            }
            RowAct::Fill { gate, act, .. } => gate.line("Enter", act),
            RowAct::Send { gate, act, .. } | RowAct::Told { gate, act, .. } => {
                gate.line("Enter", act)
            }
            RowAct::Open { .. } | RowAct::Read => None,
        };
        let terms = match &row.act {
            RowAct::Send { terms, .. } => terms.as_str(),
            _ => "",
        };
        let terms = terms.lines().map(|line| Line::raw(line.to_owned()));
        let lines = enter.into_iter().chain(terms).chain((row.detail)());
        lines
            .flat_map(|line| wrapped(&line, text_width()))
            .collect()
    }

    pub fn draw(&self, frame: &mut Frame<'_>, area: Rect, feeds: DeskFeeds<'_>) {
        if !self.open || area.width < 4 || area.height < 3 {
            return;
        }
        let border = Style::default().fg(T::COLOR);
        let window = Block::default().borders(Borders::ALL).border_style(border);
        if area.width < 52 || area.height < 16 {
            frame.render_widget(Clear, area);
            let block = window.title(format!(" {}: {} ", T::DESK, self.tab.label()));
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
        let h = area.height.min(DESK_HEIGHT);
        let popup = Rect {
            x: area.x + (area.width.saturating_sub(w)) / 2,
            y: area.y + (area.height.saturating_sub(h)) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, popup);

        let mut title = vec![Span::raw(format!(" {}: ", T::DESK))];
        for (i, tab) in T::ALL.iter().enumerate() {
            let label = format!("{}:{} ", i + 1, tab.label());
            let style = if *tab == self.tab {
                Style::default()
                    .fg(Color::Black)
                    .bg(T::COLOR)
                    .add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(Color::DarkGray)
            };
            title.push(Span::styled(label, style));
        }
        let block = window.title(Line::from(title));
        let inner = block.inner(popup);
        frame.render_widget(block, popup);

        let mut lines = self.lines(feeds);
        let stops: Vec<&DeskLine<'_>> = lines.iter().filter(|line| line.key().is_some()).collect();
        let missing = self.missing_in(&stops).map(note);
        let cursor = missing.is_none().then(|| self.cursor_in(&stops));
        if let Some(missing) = missing {
            // Under the heading.
            lines.insert(1, DeskLine::Note(missing));
        }
        let stops: Vec<&DeskLine<'_>> = lines.iter().filter(|line| line.key().is_some()).collect();
        let (rows, at) = self.list(&lines, cursor);
        // The list gets half of the room at most, and what is below it the rest.
        let half = inner.height.saturating_sub(2) / 2;
        let height = u16::try_from(rows.len()).unwrap_or(half).min(half);
        let [head, list, below, foot] = Layout::vertical([
            Constraint::Length(1),
            Constraint::Length(height),
            Constraint::Min(3),
            Constraint::Length(1),
        ])
        .areas(inner);
        let head_text = format!(
            " {} — Select an action and press Enter (r: refresh tab)",
            self.tab.label()
        );
        frame.render_widget(Paragraph::new(Line::from(heading(head_text))), head);
        let height = usize::from(height);
        // One more line than the cursor's own, so that the next one can be seen.
        let top = (at + 2)
            .saturating_sub(height)
            .min(rows.len().saturating_sub(height));
        let rows: Vec<Line<'static>> = rows.into_iter().skip(top).take(height).collect();
        frame.render_widget(Paragraph::new(rows), list);

        match cursor.and_then(|at| stops.get(at)).copied() {
            Some(DeskLine::Row(row)) => {
                let answers = u16::try_from(self.log_lines.len().clamp(1, ANSWER_ROWS));
                let answers = Constraint::Length(1 + answers.unwrap_or(1));
                let [detail, answers] =
                    Layout::vertical([Constraint::Min(3), answers]).areas(below);
                let lines = self.detail(row, self.waits(feeds));
                let long = lines.len() >= usize::from(detail.height);
                let scroll = if long { SCROLL } else { "" };
                let block = pane(format!(" {}{scroll} ", row.title));
                let inner = block.inner(detail);
                frame.render_widget(block, detail);
                // Details that fit do not scroll away.
                let height = usize::from(inner.height);
                let top = self.detail_scroll.min(lines.len().saturating_sub(height));
                let lines: Vec<Line<'static>> = lines.into_iter().skip(top).take(height).collect();
                frame.render_widget(Paragraph::new(lines), inner);
                self.draw_answers(frame, answers, None);
            }
            _ => self.draw_answers(frame, below, Some(self.log_scroll)),
        }

        let (footer, color) = match &self.armed {
            Some((Press { command, does, .. }, _)) => {
                let run = if does.is_empty() {
                    format!("run {command}")
                } else {
                    // The rest can hold a name.
                    let mut does = does.chars();
                    let first = does.next().into_iter().flat_map(char::to_lowercase);
                    let does: String = first.chain(does).collect();
                    format!("{does} ({command})")
                };
                let text = format!("Press Enter again to {run} — any other key cancels");
                (text, Color::Yellow)
            }
            None => {
                let text = format!(
                    "1-{} / Tab: switch tab  Up/Down: select  Enter: run/prefill  r: refresh  \
                     PgUp/PgDn: scroll  Esc: close",
                    T::ALL.len()
                );
                (text, Color::Cyan)
            }
        };
        let footer = Span::styled(footer, Style::default().fg(color));
        frame.render_widget(Paragraph::new(Line::from(footer)), foot);
    }

    /// The list as it is drawn, and which of its rows has the cursor.
    fn list(&self, lines: &[DeskLine<'_>], cursor: Option<usize>) -> (Vec<Line<'static>>, usize) {
        let mut rows = Vec::with_capacity(lines.len());
        let (mut at, mut stop) = (0, 0);
        for line in lines {
            let text = match line {
                DeskLine::Heading(text) => {
                    rows.push(Line::from(heading(format!(" {text}"))));
                    continue;
                }
                DeskLine::Note(note) => {
                    let mut note = note.clone();
                    note.spans.insert(0, Span::raw("  "));
                    rows.extend(wrapped(&note, text_width()));
                    continue;
                }
                DeskLine::Row(row) => row.label.clone(),
                DeskLine::Action(action) => self.action_text(action),
            };
            let selected = Some(stop) == cursor;
            if selected {
                at = rows.len();
            }
            stop += 1;
            let style = match (selected, &self.armed) {
                (true, Some(_)) => Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
                (true, None) => Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
                (false, _) => Style::default().fg(Color::White),
            };
            let mark = if selected { "> " } else { "  " };
            rows.push(Line::from(Span::styled(format!("{mark}{text}"), style)));
        }
        (rows, at)
    }

    fn action_text(&self, action: &DeskAction) -> String {
        let command = action.command;
        let armed = self
            .armed
            .as_ref()
            .is_some_and(|(armed, _)| armed.command == command);
        let suffix = if armed {
            format!("[Confirm: press Enter again for {command}]")
        } else if action.prefill_only {
            format!("[composer: {}]", command.trim())
        } else if action.confirm_required {
            format!("({command} — confirm)")
        } else {
            format!("({command})")
        };
        format!("{:<32} {suffix}", action.label)
    }

    /// The game's answers, the newest at the end, or `scroll` rows before that.
    fn draw_answers(&self, frame: &mut Frame<'_>, area: Rect, scroll: Option<usize>) {
        let total = self.log_lines.len();
        let keys = scroll.map_or("", |_| SCROLL);
        let block = pane(format!(" {} ({total} lines){keys} ", T::ANSWERS));
        let inner = block.inner(area);
        frame.render_widget(block, area);
        let height = usize::from(inner.height);
        let start = total
            .saturating_sub(scroll.unwrap_or(0))
            .saturating_sub(height);
        let rows: Vec<Line<'static>> = if total > 0 {
            let shown = self.log_lines.iter().skip(start).take(height);
            shown
                .map(|line| Line::styled(line.clone(), Style::default().fg(Color::Gray)))
                .collect()
        } else {
            let text = "Select an action and press Enter: the answer shows here.";
            vec![Line::styled(text, Style::default().fg(Color::DarkGray))]
        };
        frame.render_widget(Paragraph::new(rows), inner);
    }
}

/// How many columns a line inside a desk has.
fn text_width() -> usize {
    usize::from(DESK_WIDTH) - 2
}

fn pane(title: String) -> Block<'static> {
    Block::default()
        .borders(Borders::TOP)
        .border_style(Style::default().fg(Color::DarkGray))
        .title(title)
}

fn heading(text: String) -> Span<'static> {
    Span::styled(
        text,
        Style::default()
            .fg(Color::Yellow)
            .add_modifier(Modifier::BOLD),
    )
}

/// A line in as many rows as it takes.
pub(super) fn wrapped(line: &Line<'static>, width: usize) -> Vec<Line<'static>> {
    let rows = wrap_spans(&line.spans, width);
    rows.into_iter()
        .map(|spans| Line::from(spans).style(line.style))
        .collect()
}

// ---- Rows from a feed ----------------------------------------------------------------------------

/// What stands for a field that the server did not send. It is neither zero nor "no".
pub const UNKNOWN: &str = "unknown";
/// The same for a list.
pub const UNKNOWN_LIST: &str = "What is in this list is unknown.";
/// Stands under a list of which the server could not read every record.
const UNREADABLE: &str = "A record cannot be read, so there can be more.";

/// A field in one line of text: [`UNKNOWN`] when it is not there, and "none" when the server sent `null`.
pub fn word(row: &Value, key: &str) -> String {
    match row.get(key) {
        None => UNKNOWN.to_owned(),
        Some(Value::Null) => "none".to_owned(),
        Some(Value::String(text)) => clean(&text.replace('\n', " ")),
        Some(other) => other.to_string(),
    }
}

/// The lines of a longer text, each a line of its own.
pub fn prose(text: &str) -> impl Iterator<Item = Line<'static>> {
    text.lines().map(|line| Line::raw(clean(line)))
}

/// The first `width` characters of `text`, with "…" when there are more, filled up with spaces.
pub fn column(text: &str, width: usize) -> String {
    let long = text.chars().count() > width;
    let kept: String = text
        .chars()
        .take(if long { width.saturating_sub(1) } else { width })
        .collect();
    let kept = if long { format!("{kept}…") } else { kept };
    format!("{kept:<width$}")
}

/// A length of time in the largest unit that fits, as `+jobs` and `+intel` print an age.
pub fn span_words(seconds: i64) -> String {
    match seconds.max(0) {
        s @ 0..60 => format!("{s}s"),
        s @ 60..3_600 => format!("{}m", s / 60),
        s @ 3_600..86_400 => format!("{}h", s / 3_600),
        s => format!("{}d", s / 86_400),
    }
}

/// The clocks of an answer, and the seconds since then.
pub struct Clock {
    now_ic: Option<i64>,
    now_utc: Option<i64>,
    passed: i64,
}

impl Clock {
    #[must_use]
    pub fn of(section: &Section, now: i64) -> Self {
        let header = section.frame();
        let now_utc = header["now_utc"].as_i64();
        Self {
            now_ic: header["now_ic"].as_i64(),
            now_utc,
            passed: now_utc.map_or(0, |read| now.saturating_sub(read).max(0)),
        }
    }

    /// The real seconds until a moment of the IC clock.
    #[must_use]
    pub fn to_ic(&self, at: &Value) -> Option<i64> {
        let left = at.as_i64()?.saturating_sub(self.now_ic?);
        Some(left.div_euclid(IC_RATE).saturating_sub(self.passed))
    }

    /// The real seconds until a moment of the real clock.
    #[must_use]
    pub fn to_utc(&self, at: &Value) -> Option<i64> {
        let left = at.as_i64()?.saturating_sub(self.now_utc?);
        Some(left.saturating_sub(self.passed))
    }
}

/// How long before `now` the moment in `row[key]` was, both on one clock.
pub fn age(row: &Value, key: &str, now: Option<i64>) -> String {
    match (row.get(key).and_then(Value::as_i64), now) {
        (Some(at), Some(now)) => span_words(now.saturating_sub(at)),
        _ => UNKNOWN.to_owned(),
    }
}

/// The rows of a list.
pub fn rows_of(list: &Value) -> impl Iterator<Item = &Value> {
    list["rows"].as_array().into_iter().flatten()
}

/// How many rows of a list the server left out, in words.
pub fn cut_note(list: &Value) -> Option<Line<'static>> {
    (list["truncated"] == true).then(|| {
        let sent = u64::try_from(rows_of(list).count()).unwrap_or(u64::MAX);
        note(&match list["total"].as_u64() {
            Some(total) => format!("{} more not shown.", total.saturating_sub(sent)),
            None => "There are more, which are not shown.".to_owned(),
        })
    })
}

/// A dim line.
pub fn note(text: &str) -> Line<'static> {
    Line::from(dim_span_owned(text))
}

/// **One section in the list of a tab**, under its heading. Where there is no section to draw, it says
/// why, with the words that every window has for that.
pub fn section_rows<'a>(
    title: impl Into<Cow<'static, str>>,
    view: &'a SectionView,
    rows: impl FnOnce(&'a Section) -> Vec<DeskLine<'a>>,
) -> Vec<DeskLine<'a>> {
    let mut lines = vec![DeskLine::Heading(title.into())];
    let why = section_lines(view, "r", |_| Vec::new());
    lines.extend(why.into_iter().map(DeskLine::Note));
    if let SectionView::Data(section) = view {
        lines.extend(rows(section));
    }
    lines
}

/// The rows of a list that the server can cut, or `empty` when it has none for the reader.
pub fn list_rows<'a>(
    list: &'a Value,
    empty: &str,
    row: impl Fn(&'a Value) -> Option<FeedRow<'a>>,
) -> Vec<DeskLine<'a>> {
    grouped_rows(list, empty, |of| {
        row(of).map(DeskLine::Row).into_iter().collect()
    })
}

/// The same for a list whose rows each take several lines: what the row says, and a line for each act on it.
pub fn grouped_rows<'a>(
    list: &'a Value,
    empty: &str,
    group: impl Fn(&'a Value) -> Vec<DeskLine<'a>>,
) -> Vec<DeskLine<'a>> {
    if !list["rows"].is_array() {
        return vec![DeskLine::Note(note(UNKNOWN_LIST))];
    }
    let mut lines: Vec<DeskLine<'a>> = rows_of(list).flat_map(group).collect();
    if list["record_unreadable"] == true {
        // Nobody can tell whose it is.
        lines.push(DeskLine::Note(note(UNREADABLE)));
    } else if lines.is_empty() {
        lines.push(DeskLine::Note(note(empty)));
    }
    lines.extend(cut_note(list).map(DeskLine::Note));
    lines
}
