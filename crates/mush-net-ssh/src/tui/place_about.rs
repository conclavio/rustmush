//! **What a port or a mining site is**, and why a pilot goes there. The server gives it as `about` with each row that
//! stands for one, in `port.passage`, `body.ground` and `sky.chart`. A place without a text has none, and an older
//! server sends none. The twin is `web/src/lib/tacsim/placeAbout.ts`.

use ratatui::style::{Modifier, Style};
use ratatui::text::{Line, Span};
use serde_json::Value;

use super::render::{PaneRow, clean};

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PlaceAbout {
    /// A few words, for a row of a list.
    pub kind: String,
    pub about: String,
    pub why: String,
}

impl PlaceAbout {
    /// The text of a row that stands for a place.
    #[must_use]
    pub fn of(row: &Value) -> Option<PlaceAbout> {
        let said = |key: &str| row["about"][key].as_str().map(clean);
        Some(PlaceAbout {
            kind: said("kind")?,
            about: said("about")?,
            why: said("why")?,
        })
    }
}

/// The texts of the places that the server's lines are about, for a pane that scrolls and wraps.
pub struct Places(Vec<(Vec<String>, Vec<PaneRow>)>);

impl Places {
    /// Each row, the name of its place, and how the lines about it begin.
    pub fn new<'a>(rows: impl Iterator<Item = (&'a Value, String, Vec<String>)>) -> Places {
        let told = rows.filter_map(|(row, name, lines)| {
            let place = PlaceAbout::of(row)?;
            let head = format!("{}: {}", clean(&name), place.kind);
            let head = Span::styled(head, Style::default().add_modifier(Modifier::BOLD));
            let text = [head, Span::raw(place.about), Span::raw(place.why)];
            let text = text.map(|span| PaneRow::plain(Line::from(span)));
            Some((lines, text.to_vec()))
        });
        Places(told.collect())
    }

    /// Only the name and the kind of each, for a pane that cuts its lines and does not scroll. The words for its
    /// heading name the `keys` that show the rest, and are empty when no place has a text.
    pub fn only_kinds(&mut self, keys: &str) -> String {
        for (_, text) in &mut self.0 {
            text.truncate(1);
        }
        if self.0.is_empty() {
            String::new()
        } else {
            format!(" ({keys}: what each place is, and why to go)")
        }
    }

    /// What stands over `line`: the text of its place, once.
    pub fn over(&mut self, line: &str) -> Vec<PaneRow> {
        let line = line.trim_start();
        let is_about = |(lines, _): &(Vec<String>, _)| lines.iter().any(|it| line.starts_with(it));
        let at = self.0.iter().position(is_about);
        at.map(|at| self.0.remove(at).1).unwrap_or_default()
    }
}
