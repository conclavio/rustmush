//! What the main screen draws in little room: the people over the next step of a quest, the palette and the help
//! of the keys.

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span, Text};
use ratatui::widgets::{Block, Borders, Clear, Paragraph};

use super::{MAX_PALETTE_ROWS, TuiApp, sanitize};
use crate::tui::fit::cut_line;
use crate::tui::render::{dim_span_owned, render_who_rail, wrap_spans};

/// `lines` in `height` rows. The last row says how many `more` there are.
fn shorten(mut lines: Vec<Line<'static>>, height: usize, more: &str) -> Vec<Line<'static>> {
    if lines.len() > height && height > 0 {
        let rest = lines.len() - (height - 1);
        lines.truncate(height - 1);
        lines.push(Line::from(dim_span_owned(&format!("+{rest} {more}"))));
    }
    lines
}

impl TuiApp {
    /// The people, and under them the quests while there are any. Each side gets the rows that it needs, and
    /// when there are too few for both, neither gets less than half to help the other.
    pub(super) fn draw_who(&self, frame: &mut Frame<'_>, inner: Rect) {
        // The last line counts the people, which the top line of the screen does too.
        let mut people = render_who_rail(&self.who, &self.theme, self.caps.color, self.caps.utf8);
        let count = people.pop();
        if self.who.is_empty() {
            people = vec![Line::from(dim_span_owned("(loading...)"))];
        }
        let width = usize::from(inner.width);
        let lines = self.quest_rail_lines();
        let wrapped = lines.iter().flat_map(|it| wrap_spans(&it.spans, width));
        let quests: Vec<Line<'static>> = wrapped.map(Line::from).collect();
        let height = usize::from(inner.height);
        if quests.is_empty() || height < 5 {
            if people.len() < height && !self.who.is_empty() {
                people.extend(count);
            }
            let people = shorten(people, height, "more");
            frame.render_widget(Paragraph::new(Text::from(people)), inner);
            return;
        }
        // With the rule over the quests.
        let want = quests.len() + 1;
        let spare = height.saturating_sub(people.len());
        let quest_rows = want.min(spare.max(height / 2)).max(3);
        let [who, rail] = Layout::vertical([
            Constraint::Min(0),
            Constraint::Length(u16::try_from(quest_rows).unwrap_or(u16::MAX)),
        ])
        .areas(inner);
        let people = shorten(people, usize::from(who.height), "more");
        frame.render_widget(Paragraph::new(Text::from(people)), who);
        // The rule says how many lines are missing, so that no line of the next step is lost to it.
        let title = match quests.len().saturating_sub(quest_rows - 1) {
            0 => " Quests [F11] ".to_owned(),
            rest => format!(" Quests [F11] +{rest} "),
        };
        let block = Block::default()
            .borders(Borders::TOP)
            .border_style(Style::default().fg(Color::Yellow))
            .title(title);
        frame.render_widget(Paragraph::new(Text::from(quests)).block(block), rail);
    }

    pub(super) fn draw_palette(&self, frame: &mut Frame<'_>, body: Rect) {
        let Some(p) = &self.palette else {
            return;
        };
        let rows = p.entries.len().clamp(1, MAX_PALETTE_ROWS);
        let h = u16::try_from(rows + 2).unwrap_or(u16::MAX).min(body.height);
        if h < 3 || body.width < 10 {
            return;
        }
        let first = p.selected.saturating_sub(rows - 1);
        let lines: Vec<Line<'static>> = if p.entries.is_empty() {
            vec![Line::from(dim_span_owned("(no matches)"))]
        } else {
            p.entries
                .iter()
                .enumerate()
                .skip(first)
                .take(rows)
                .map(|(i, e)| {
                    let text = format!("{:<20} {}", sanitize(&e.label), sanitize(&e.detail));
                    let mut style = if e.quest_action.is_some() {
                        let col = if e.label.contains("[RECOVER RIG FIRST]")
                            || e.detail.contains("[RECOVER RIG FIRST]")
                        {
                            Color::LightRed
                        } else if e.label.starts_with("[?]")
                            || e.label.contains("[ORE HOLD READY]")
                            || e.detail.contains("[ORE HOLD READY]")
                            || e.detail.contains("[READY]")
                            || e.detail.contains("[HOLD READY]")
                        {
                            Color::Green
                        } else {
                            Color::Yellow
                        };
                        Style::default().fg(col).add_modifier(Modifier::BOLD)
                    } else {
                        Style::default()
                    };
                    if i == p.selected {
                        style = style.add_modifier(Modifier::REVERSED);
                    }
                    Line::from(Span::styled(text, style))
                })
                .collect()
        };
        let longest = lines.iter().map(Line::width).max().unwrap_or(0);
        let w = u16::try_from(longest + 2).unwrap_or(u16::MAX);
        let area = Rect {
            x: body.x,
            y: body.y + body.height - h,
            width: w.max(60).min(body.width),
            height: h,
        };
        frame.render_widget(Clear, area);
        let text_width = usize::from(area.width - 2);
        let lines: Vec<Line<'static>> = lines
            .into_iter()
            .map(|line| cut_line(line, text_width))
            .collect();
        let block = Block::default().borders(Borders::ALL).title("palette");
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), area);
    }

    pub(super) fn draw_help(&self, frame: &mut Frame<'_>, area: Rect) {
        let mut lines: Vec<Line<'static>> = vec![
            Line::from(Span::styled(
                format!("{} screen", self.screen().name),
                Style::default().add_modifier(Modifier::BOLD),
            )),
            Line::from("0-9 screens   Tab focus   Up/Down PgUp/PgDn scroll   g/G top/bottom"),
            Line::from("g (or /history) at the top loads older scene history from the server"),
            Line::from("/clear hides what is on screen; @notui then @tui starts a fresh view"),
            Line::from("Enter type   \" : ; \\ + / open the box   ^K palette   ^P mode   ^] leave"),
            Line::from("In the box: Alt+key = the nav key   Esc keeps the draft   Enter stays"),
            Line::from("Alt+letter opens a lettered screen where the server publishes one"),
            Line::from("(c: the sky chart, q: the quarry, m: the market)"),
            Line::from("F10 or /minds: owned mind cards, ordered rules and read-only source"),
            Line::from("F11 quests   F12 World Affairs   ^B Squad desk   ^F your avatar's look"),
            Line::from("^Y first offer to the box   Alt+Shift+X clears offers   /mouse on or off"),
            Line::from("^L opens a question of the game that waits; Esc sets one aside"),
            Line::from(""),
        ];
        for b in self.keys() {
            lines.push(Line::from(format!("{}  {}", b.key, b.label)));
        }
        if self.screen().exits_are_keys && !self.exit_keys.is_empty() {
            let exits: Vec<String> = self
                .exit_keys
                .iter()
                .map(|(k, n)| format!("{k} {}", sanitize(n)))
                .collect();
            lines.push(Line::from(format!("exits: {}", exits.join("  "))));
        }
        let w = area.width.min(76);
        if area.height < 3 || w < 10 {
            return;
        }
        // On a low terminal the way out stays, and what is over it says that it is cut.
        let width = usize::from(w - 2);
        let mut lines: Vec<Line<'static>> = lines
            .iter()
            .flat_map(|line| wrap_spans(&line.spans, width))
            .map(Line::from)
            .collect();
        lines.push(Line::from(""));
        lines = shorten(lines, usize::from(area.height - 3), "more lines");
        lines.push(Line::from(dim_span_owned("Esc closes")));
        let h = u16::try_from(lines.len() + 2)
            .unwrap_or(u16::MAX)
            .min(area.height);
        let rect = Rect {
            x: area.x + (area.width - w) / 2,
            y: area.y + (area.height - h) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, rect);
        let block = Block::default().borders(Borders::ALL).title("help");
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), rect);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_list_that_is_too_long_says_how_many_rows_are_missing() {
        let rows = |count: usize| vec![Line::from("one"); count];
        assert_eq!(shorten(rows(3), 3, "more"), rows(3));
        let short = shorten(rows(5), 3, "more");
        assert_eq!(short.len(), 3);
        assert_eq!(short[2].to_string(), "+3 more");
    }
}
