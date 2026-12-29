//! **A site with echoes** (the lode test): a sounding tells how a pocket sounds and not what it holds, and a rig brings up a mix
//! of goods, one core at a time. The words, names and worths are the server's. The twin of the web is `tacsim/lode.ts`.

use std::collections::{HashMap, HashSet};

use ratatui::style::{Color, Modifier, Style};
use ratatui::text::Line;
use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;
use super::full_hold::amount;
use super::quests::reference;
use super::trade_desk::normalize_good_code;

/// Whether the server marks a good as a find: a thing to keep or to sell by itself, and not with the rest of a hold.
#[must_use]
pub fn is_find(good: &str) -> bool {
    reference()["goods"][normalize_good_code(good).as_str()]["is_find"] == true
}

/// How an echo is drawn: in the color of its group, an odd one bold. None for a reading that is no echo.
#[must_use]
pub fn echo_style(reading: &Value) -> Option<Style> {
    let hint = &reading["hint"];
    if hint["strength"].as_str()? == "odd" {
        let style = Style::default().fg(Color::Magenta);
        return Some(style.add_modifier(Modifier::BOLD));
    }
    Some(match hint["group"].as_str() {
        Some("metallic") => Style::default().fg(Color::White),
        Some("heavy") => Style::default().fg(Color::Yellow),
        Some("briny") => Style::default().fg(Color::Cyan),
        Some("dark") => Style::default().fg(Color::LightRed),
        _ => Style::default(),
    })
}

fn contents(rig: &Value) -> &[Value] {
    rig["contents"].as_array().map_or(&[], Vec::as_slice)
}

fn label(good: &Value) -> String {
    let label = good["label"].as_str().or_else(|| good["good"].as_str());
    sanitize(label.unwrap_or_default())
}

/// `2 cases cobalt bloom, 5 cases penny copper, 1 t metal ore`: the best four, and how many kinds more.
fn hopper_words(contents: &[Value]) -> String {
    const SHOWN: usize = 4;
    let words = contents.iter().take(SHOWN).map(|good| {
        let unit = sanitize(good["unit"].as_str().unwrap_or_default());
        let qty = good["qty"].as_i64().unwrap_or(0);
        format!("{} {}", amount(qty, &unit), label(good))
    });
    let words = words.collect::<Vec<_>>().join(", ");
    match contents.len().saturating_sub(SHOWN) {
        0 => words,
        more => format!("{words} and {more} more"),
    }
}

/// The rows below a rig: the mix in its hopper, what it found, and what the drill says of the next core. `key` is the order
/// that the key `m` gives: where it is not the next core of this rig, the row says the order for that.
#[must_use]
pub fn rig_lines(rig: &Value, key: Option<&str>) -> Vec<Line<'static>> {
    let mut lines = Vec::new();
    let mix = contents(rig);
    if !mix.is_empty() {
        let worth = rig["hopper_worth_cr"].as_i64();
        let worth = worth.map_or_else(String::new, |cr| format!(", about {cr} cr"));
        lines.push(Line::from(format!("    {}{worth}", hopper_words(mix))));
    }
    let bold = |color| Style::default().fg(color).add_modifier(Modifier::BOLD);
    if let Some(title) = rig["find"]["title"].as_str() {
        let style = bold(Color::Magenta);
        lines.push(Line::styled(format!("    {}", sanitize(title)), style));
        let story = rig["find"]["lines"].as_array().into_iter().flatten();
        for line in story.filter_map(Value::as_str) {
            lines.push(Line::from(format!("    {}", sanitize(line))));
        }
    }
    if let Some(text) = rig["ask"]["text"].as_str() {
        lines.push(Line::from(format!("    {}", sanitize(text))));
        if let Some(yes) = rig["ask"]["yes"].as_str().map(sanitize) {
            let by = if key == Some(yes.as_str()) { "m" } else { &yes };
            // With no clear sign the next core can be a last one of 1 t, which nothing crushes.
            let of = match rig["ask"]["sign"].as_str() {
                Some("none") => "100 full cores",
                _ => "100",
            };
            let words = match rig["ask"]["crush_pct"].as_i64().unwrap_or(0) {
                0 => format!("    {by}: go deeper"),
                risk => format!("    {by}: go deeper ({risk} in {of} crushed)"),
            };
            lines.push(Line::styled(words, bold(Color::Green)));
        }
    }
    lines
}

/// The order to drill that a key gives at a site with echoes: the ore that the tracked quest `wants`, when the pocket under
/// the rig has it, and else the core that the drill asks about. The next core of that same ore is the one that the drill asks
/// about. None at another site.
#[must_use]
pub fn drill_order(frame: Option<&Value>, slot: u8, wants: Option<&str>) -> Option<String> {
    let site = &frame?["site"];
    if site["echoes"] != true {
        return None;
    }
    let mut rigs = site["rigs"].as_array()?.iter();
    let rig = rigs.find(|rig| rig["slot"].as_u64() == Some(u64::from(slot)));
    let cell = |row: &Value| Some((row["cell"][0].as_i64()?, row["cell"][1].as_i64()?));
    let at = rig.and_then(cell);
    let has = |family: &&str| {
        let mut readings = site["readings"].as_array().into_iter().flatten();
        readings.any(|row| {
            // A rig works a pocket from one cell away.
            let near = cell(row).zip(at);
            row["hint"].is_object()
                && row["family"] == **family
                && near.is_some_and(|((x, y), (to_x, to_y))| {
                    x.abs_diff(to_x).max(y.abs_diff(to_y)) <= 1
                })
        })
    };
    let yes = rig.and_then(|rig| rig["ask"]["yes"].as_str());
    let asks = |family: &str| yes.is_some_and(|yes| yes.contains(&format!(" mine {family} at=")));
    if let Some(family) = wants.filter(|it| !asks(it)).filter(has) {
        return Some(format!("+tv/{slot} mine {family} go"));
    }
    Some(yes.map_or_else(|| format!("+tv/{slot} mine go"), sanitize))
}

/// **What a rig has brought up that the player has not been told of.** What a rig holds when it is first heard of, as at login,
/// is no news. A rig is named by the caller: a `site.map` has its mark, and a `tv.status` its own number.
#[derive(Debug, Default)]
pub struct LodeNews {
    rigs: HashSet<String>,
    finds: HashSet<String>,
    held: HashMap<String, HashMap<String, i64>>,
}

impl LodeNews {
    /// The news in a `site.map`.
    pub fn site(&mut self, frame: &Value) -> Vec<String> {
        let rigs = frame["site"]["rigs"].as_array();
        let mut news = Vec::new();
        for rig in rigs.into_iter().flatten() {
            let mark = rig["mark"].as_str().unwrap_or_default();
            news.extend(self.find(mark, rig));
            news.extend(self.prize(mark, rig));
        }
        news
    }

    /// The news in a `tv.status`, which comes on every screen.
    pub fn status(&mut self, frame: &Value) -> Option<String> {
        let rig = &frame["rig"];
        let tv = rig["tv"].as_u64()?;
        self.find(&format!("#{tv}"), rig)
    }

    fn find(&mut self, name: &str, rig: &Value) -> Option<String> {
        let known = !self.rigs.insert(name.to_owned());
        let id = rig["find"]["id"].as_str()?;
        if !self.finds.insert(id.to_owned()) || !known {
            return None;
        }
        let title = sanitize(rig["find"]["title"].as_str().unwrap_or_default());
        Some(format!("Rig {} brought up a find: {title}", rig["slot"]))
    }

    /// The best mineral that is new in a hopper, of those that the server marks as a `prize`.
    fn prize(&mut self, name: &str, rig: &Value) -> Option<String> {
        rig["contents"].as_array()?;
        let read = |good: &Value| Some((good["good"].as_str()?.to_owned(), good["qty"].as_i64()?));
        let now = contents(rig).iter().filter_map(read).collect();
        let before = self.held.insert(name.to_owned(), now)?;
        contents(rig).iter().find_map(|good| {
            let (id, qty) = read(good)?;
            let more = qty - before.get(&id).copied().unwrap_or(0);
            if more <= 0 || good["prize"] != true {
                return None;
            }
            let worth = good["worth_cr"].as_i64()?;
            let unit = sanitize(good["unit"].as_str().unwrap_or_default());
            let worth = worth.saturating_mul(more) / qty;
            Some(format!(
                "Rig {} brought up {} {}, about {worth} cr",
                rig["slot"],
                amount(more, &unit),
                label(good)
            ))
        })
    }
}

#[cfg(test)]
mod tests;
