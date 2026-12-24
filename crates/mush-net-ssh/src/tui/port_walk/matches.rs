//! **The last matches of the simulator** on the Sim tab of the port drawer (doc 53 unit CL.52), from
//! `simulator_history` of `port.trade`: what `SIM HISTORY` tells where the player stands, and the way to
//! a replay. The twins are `simHistory` in `tradeFeeds.ts` and Unity's `TacSimSimHistory`, and all three
//! say the same.

use super::super::desk::{UNKNOWN, UNKNOWN_LIST, note, word, wrapped};
use super::super::port_feeds::{Gate, SectionView, section_lines};
use super::*;

/// One match or run.
#[derive(Debug, PartialEq)]
struct MatchRow {
    /// What `SIM HISTORY` tells of it, in one line.
    line: String,
    /// None for a run in a ship's own simulator, which keeps no replay.
    replay: Option<Gate>,
    command: String,
}

#[derive(Debug, PartialEq)]
struct SimHistory {
    title: &'static str,
    /// The newest first, or none when the server did not say which there are.
    rows: Option<Vec<MatchRow>>,
    /// What stands in place of the rows.
    none: &'static str,
}

/// The last matches of the simulator center, or the last runs in the bay of the ship.
fn sim_history(section: &Value) -> SimHistory {
    let is_null = |key: &str| section.get(key).is_some_and(Value::is_null);
    let in_ship = is_null("matches") && !is_null("runs");
    let (title, list, row, empty): (_, _, fn(&Value) -> MatchRow, _) = if in_ship {
        (
            "Last runs",
            &section["runs"],
            run_row,
            "No completed runs logged yet.",
        )
    } else {
        (
            "Last matches",
            &section["matches"],
            match_row,
            "The center has no finished match on record.",
        )
    };
    let rows = list.as_array().map(|rows| rows.iter().map(row).collect());
    let none = if rows.is_some() { empty } else { UNKNOWN_LIST };
    SimHistory { title, rows, none }
}

fn match_row(row: &Value) -> MatchRow {
    let id = word(row, "match_id");
    let mode = match row.get("mode") {
        // A skirmish has no tag, and neither has a match whose record does not say.
        Some(mode) if mode.is_null() || mode == "skirmish" => String::new(),
        Some(_) => format!(" [{}]", word(row, "mode")),
        None => " [mode unknown]".to_owned(),
    };
    let flew = match row["you_flew"].as_bool() {
        Some(true) => " · you flew",
        Some(false) => "",
        None => " · you flew: unknown",
    };
    let ended = row["ended_utc"].as_i64();
    // Without its number there is nothing to ask for.
    let gate = if row["match_id"].is_number() {
        row
    } else {
        &Value::Null
    };
    MatchRow {
        line: format!(
            "#{id} · {}{mode} · {} · {} v {} · {}{flew}",
            word(row, "outcome_text"),
            match_time(row, "arena_ms"),
            word(row, "red_count"),
            word(row, "blue_count"),
            ended.map_or_else(|| UNKNOWN.to_owned(), utc_minute),
        ),
        replay: Some(Gate::of(gate, "can_replay")),
        command: format!("SIM REPLAY {id}"),
    }
}

fn run_row(row: &Value) -> MatchRow {
    let score = if row.get("score").is_some_and(Value::is_null) {
        "not scored".to_owned()
    } else {
        format!("{} pts", word(row, "score"))
    };
    MatchRow {
        line: format!(
            "{} — {} · {} · {score}",
            word(row, "label"),
            word(row, "outcome"),
            match_time(row, "elapsed_ms"),
        ),
        replay: None,
        command: String::new(),
    }
}

/// `4 m 32 s`, as the server says it.
fn match_time(row: &Value, key: &str) -> String {
    let Some(ms) = row[key].as_i64() else {
        return UNKNOWN.to_owned();
    };
    let secs = ms.max(0) / 1_000;
    let (hours, minutes, seconds) = (secs / 3_600, secs % 3_600 / 60, secs % 60);
    match (hours, minutes) {
        (0, 0) => format!("{seconds} s"),
        (0, _) => format!("{minutes} m {seconds} s"),
        _ => format!("{hours} h {minutes} m {seconds} s"),
    }
}

/// `2026-09-24 14:02 UTC`. The date is reckoned from the first of March of the year 0, so that a leap day
/// is the last day of its year.
fn utc_minute(utc: i64) -> String {
    let (days, second) = (utc.div_euclid(86_400) + 719_468, utc.rem_euclid(86_400));
    let (era, day) = (days.div_euclid(146_097), days.rem_euclid(146_097));
    let year = (day - day / 1_460 + day / 36_524 - day / 146_096) / 365;
    let day = day - (365 * year + year / 4 - year / 100);
    let month = (5 * day + 2) / 153;
    let day = day - (153 * month + 2) / 5 + 1;
    let month = if month < 10 { month + 3 } else { month - 9 };
    let year = era * 400 + year + i64::from(month <= 2);
    let (hour, minute) = (second / 3_600, second % 3_600 / 60);
    format!("{year:04}-{month:02}-{day:02} {hour:02}:{minute:02} UTC")
}

/// The list in place of the simulator's own rows, while it is open.
#[derive(Clone, Debug)]
pub(super) struct MatchList {
    pub(super) open: bool,
    view: SectionView,
}

impl Default for MatchList {
    fn default() -> MatchList {
        MatchList {
            open: false,
            view: SectionView::Loading,
        }
    }
}

impl MatchList {
    /// Call it before each paint: the keys act on what was drawn.
    pub(super) fn observe(&mut self, view: &SectionView) {
        self.view = view.clone();
    }

    fn history(&self) -> Option<SimHistory> {
        match &self.view {
            SectionView::Data(section) => Some(sim_history(section.data())),
            _ => None,
        }
    }

    fn rows(&self) -> Vec<MatchRow> {
        self.history()
            .and_then(|last| last.rows)
            .unwrap_or_default()
    }

    /// The heading, what Enter does on the row at `cursor`, and as many rows as fit into `height`. The
    /// docked drawer is narrower than most rows: the one at `cursor` and every note stand whole. Where the
    /// height is short too, the notes give way to the first line of that row.
    pub(super) fn lines(&self, cursor: usize, width: usize, height: usize) -> Vec<Line<'static>> {
        let last = self.history();
        let title = last.as_ref().map_or("Last matches", |last| last.title);
        let mut lines = vec![Line::styled(
            format!("{title}   r: ask again  H: back"),
            Style::default()
                .fg(Color::Cyan)
                .add_modifier(Modifier::BOLD),
        )];
        let mut notes = section_lines(&self.view, "r", |_| Vec::new());
        let Some(last) = last else {
            lines.extend(notes.iter().flat_map(|note| wrapped(note, width)));
            return lines;
        };
        let rows = last.rows.unwrap_or_default();
        let cursor = cursor.min(rows.len().saturating_sub(1));
        let gate = rows.get(cursor).and_then(|row| row.replay.as_ref());
        notes.extend(gate.and_then(|gate| gate.line("Enter", "Watch the replay")));
        let mut notes: Vec<_> = notes.iter().map(|note| wrapped(note, width)).collect();
        // What the heading and one line of the list leave.
        let spare = height.saturating_sub(2);
        if notes.iter().map(Vec::len).sum::<usize>() > spare {
            notes.iter_mut().for_each(|note| note.truncate(1));
        }
        lines.extend(notes.into_iter().flatten().take(spare));
        if rows.is_empty() {
            lines.push(note(last.none));
            return lines;
        }
        let text_width = width.saturating_sub(2);
        let whole = |row: &MatchRow| wrapped(&Line::raw(row.line.clone()), text_width);
        let chosen = rows.get(cursor).map(whole).unwrap_or_default();
        let taken = lines.len() + chosen.len();
        let room = 1 + height.saturating_sub(taken);
        for at in visible_window(rows.len(), cursor, room) {
            if at == cursor {
                let style = Style::default().fg(Color::Green);
                for (part, text) in chosen.iter().enumerate() {
                    let mark = if part == 0 { "> " } else { "  " };
                    let style = style.add_modifier(Modifier::BOLD);
                    lines.push(Line::styled(format!("{mark}{text}"), style));
                }
            } else if let Some(row) = rows.get(at) {
                let text = truncate_str(&format!("  {}", row.line), width);
                lines.push(Line::styled(text, Style::default().fg(Color::Gray)));
            }
        }
        lines
    }
}

impl PortWalkState {
    pub(super) fn show_matches(&mut self, open: bool) {
        self.matches.open = open;
        self.cursor_row = 0;
    }

    /// A key while the list is open. False for one that is the drawer's own.
    pub(super) fn match_list_key(&mut self, key: &Key, out: &mut WalkKeyOutcome) -> bool {
        match key {
            Key::Esc | Key::Char('H') => self.show_matches(false),
            Key::Up | Key::Char('k') => self.cursor_row = self.cursor_row.saturating_sub(1),
            Key::Down | Key::Char('j') => {
                let last = self.matches.rows().len().saturating_sub(1);
                self.cursor_row = (self.cursor_row + 1).min(last);
            }
            Key::Char('r' | 'R') => out.refresh_trade = true,
            Key::Enter | Key::Char('e' | 'E') => {
                let row = self.matches.rows().into_iter().nth(self.cursor_row);
                let open = |row: &MatchRow| row.replay == Some(Gate::Open);
                if let Some(row) = row.filter(open) {
                    self.push_drawer_log(format!("> {}", row.command));
                    out.commands.push(row.command);
                    self.close_drawer();
                }
            }
            // Its other tabs, its log, and closing it.
            Key::Tab | Key::BackTab | Key::Ctrl('t') => {
                self.matches.open = false;
                return false;
            }
            Key::PgUp | Key::PgDn => return false,
            _ => {}
        }
        true
    }
}

#[cfg(test)]
mod tests;
