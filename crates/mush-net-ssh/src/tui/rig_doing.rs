//! **What a rig does now**, from when to when: `doing` of a `tv.status` and of a rig of `site.map`. The bar, the pad and each
//! key that orders a rig read it here. The twin of the web is `tacsim/rigDoing.ts`.

use mush_proto::RoomView;
use ratatui::Frame;
use ratatui::layout::Rect;
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::Paragraph;
use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;

/// How many seconds the clock of the game goes in a real one while the server has not said: an IC day is a real hour.
const IC_RATE_AT_FIRST: i64 = 24;

fn told_rate(header: &Value) -> Option<i64> {
    let rate = header["ic_rate"].as_u64()?;
    u32::try_from(rate)
        .ok()
        .filter(|rate| *rate > 0)
        .map(i64::from)
}

/// How many seconds the clock of the game goes in a real one, by the header of an answer. Whatever turns the times of that
/// answer into real time reads it here.
#[must_use]
pub fn ic_rate(header: &Value) -> i64 {
    told_rate(header).unwrap_or(IC_RATE_AT_FIRST)
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RigDoing {
    /// In the server's word: `launch`, `drive`, `scan`, `sound`, `mine`, `recover`, `unload`, `dump`.
    pub kind: String,
    /// By the clock of the game, in seconds. In a run they are those of the cycle in flight.
    started_ic: i64,
    due_ic: i64,
    /// The cycle of a run, and how many it has.
    k: i64,
    cycles: i64,
    ore: String,
    /// A core from a pocket that nobody has read.
    is_core: bool,
}

const FINISHING: &str = "finishing";

/// The real time until the clock of the game shows `due_ic`, as `1:10` or `1 h 05 m`. Empty once it has passed.
#[must_use]
pub fn clock_left(due_ic: i64, now_ic: i64, rate: i64) -> String {
    let left = due_ic.saturating_sub(now_ic).max(0);
    match left.saturating_add(rate - 1) / rate {
        0 => String::new(),
        secs if secs < 3_600 => format!("{}:{:02}", secs / 60, secs % 60),
        secs => format!("{} h {:02} m", secs / 3_600, secs % 3_600 / 60),
    }
}

impl RigDoing {
    /// Reads the `rig` of a `tv.status` or a row of `site.rigs`. None when the rig does nothing.
    #[must_use]
    pub fn read(rig: &Value) -> Option<RigDoing> {
        let doing = &rig["doing"];
        let kind = sanitize(doing["kind"].as_str()?);
        Some(RigDoing {
            started_ic: doing["started_ic"].as_i64()?,
            due_ic: doing["due_ic"].as_i64()?,
            k: doing["k"].as_i64().unwrap_or(1),
            cycles: doing["cycles"].as_i64().unwrap_or(1),
            ore: sanitize(doing["ore"].as_str().unwrap_or_default()),
            is_core: kind == "mine" && rig["run"]["blind"] == true,
            kind,
        })
    }

    fn short_words(&self) -> &str {
        match self.kind.as_str() {
            "launch" => "Going down the ramp",
            "drive" => "Driving",
            "scan" => "Scanning",
            "sound" => "Sounding",
            "mine" if self.is_core => "Coring",
            "mine" => "Mining",
            "recover" => "Coming back to the bay",
            "unload" => "Unloading into the hold",
            "dump" => "Emptying the hopper",
            other => other,
        }
    }

    /// As `Mining carbon ore, cycle 2 of 4`.
    #[must_use]
    pub fn words(&self) -> String {
        let mut words = self.short_words().to_owned();
        if self.kind == "mine" && !self.is_core {
            if !self.ore.is_empty() {
                words += &format!(" {}", self.ore);
            }
            if self.cycles > 1 {
                words += &format!(", cycle {} of {}", self.k, self.cycles);
            }
        }
        words
    }

    /// The real time that is left, or that the server has yet to say what is next.
    fn left(&self, now_ic: Option<i64>, rate: i64) -> String {
        match now_ic.map(|now_ic| clock_left(self.due_ic, now_ic, rate)) {
            None => String::new(),
            Some(over) if over.is_empty() => FINISHING.to_owned(),
            Some(left) => left,
        }
    }

    #[must_use]
    pub fn time_left(&self, now_ic: Option<i64>, rate: i64) -> String {
        let left = self.left(now_ic, rate);
        if left.is_empty() || left == FINISHING {
            left
        } else {
            format!("{left} left")
        }
    }

    /// For a key that is off meanwhile, as `Mining, 1:10`.
    #[must_use]
    pub fn busy_words(&self, now_ic: Option<i64>, rate: i64) -> String {
        let left = self.left(now_ic, rate);
        let comma = if left.is_empty() { "" } else { ", " };
        format!("{}{comma}{left}", self.short_words())
    }

    /// How many of `cells` are done.
    fn done_of(&self, now_ic: Option<i64>, cells: u16) -> u16 {
        let length = self.due_ic.saturating_sub(self.started_ic);
        if length <= 0 {
            return cells;
        }
        let done = now_ic.map_or(0, |now| {
            now.saturating_sub(self.started_ic).clamp(0, length)
        });
        u16::try_from(done.saturating_mul(i64::from(cells)) / length).unwrap_or(cells)
    }

    /// Whether the server refuses this order of the rig because of what it does now. The rule is that of `busy_refusal`
    /// and `run_refusal` in `surface/act/commands.rs`: a rig does one act at a time, and one that drills also scans,
    /// sounds and looks at a way.
    #[must_use]
    pub fn refuses(&self, order: &str) -> bool {
        let Some((_, verb, rest)) = split_order(order) else {
            return false;
        };
        let goes = rest.split_whitespace().last() == Some("go");
        let is_run = self.kind == "mine";
        match verb {
            "launch" | "recover" | "dump" | "unload" => true,
            "mine" => rest.trim() != "stop",
            "scan" | "sound" => !is_run,
            "drive" => goes || !is_run,
            // These say at any time what they would do.
            "tow" | "pickup" | "scrap" => goes,
            _ => false,
        }
    }
}

/// The rig that a line orders, the verb, and what comes after it: `+tv/1 scan go` or `+tv/1/launch mind=...`.
fn split_order(line: &str) -> Option<(u8, &str, &str)> {
    let (slot, order) = line.trim().strip_prefix("+tv/")?.split_once([' ', '/'])?;
    let (verb, rest) = order.split_once(' ').unwrap_or((order, ""));
    Some((slot.parse().ok()?, verb, rest))
}

/// The rig that this line orders, or none when it orders none.
#[must_use]
pub fn rig_ordered(line: &str) -> Option<u8> {
    split_order(line).map(|(slot, ..)| slot)
}

/// **The clock of the game.** The server says it with each room, and with each answer of a port feed. Between two of them
/// it runs on here, at the rate of the game.
#[derive(Clone, Copy, Debug)]
pub struct GameClock {
    /// The time of the game, and of the terminal then, in seconds.
    read: Option<(i64, i64)>,
    rate: i64,
}

impl Default for GameClock {
    fn default() -> Self {
        Self {
            read: None,
            rate: IC_RATE_AT_FIRST,
        }
    }
}

/// A reading that is this far behind is of a clock that was set back, and not one that came late.
const SET_BACK: i64 = 3_600;

impl GameClock {
    /// The server said that the game was at `ic`. A reading is old by the way that it had to come, and never early. So of
    /// two the later one is right.
    pub fn read(&mut self, ic: i64, now: i64) {
        if self
            .at(now)
            .is_some_and(|known| known.saturating_sub(ic) >= SET_BACK)
        {
            self.read = None;
        }
        self.at_least(ic, now);
    }

    fn at_least(&mut self, ic: i64, now: i64) {
        if self.at(now).is_none_or(|known| ic > known) {
            self.read = Some((ic, now));
        }
    }

    /// Reads what a room says of the time.
    pub fn read_room(&mut self, room: &RoomView, now: i64) {
        let ic = room
            .ambient
            .get("ic_time")
            .and_then(|it| it["unix"].as_i64());
        if let Some(ic) = ic {
            self.read(ic, now);
        }
    }

    /// Reads what a feed says of the time. What a rig does has begun.
    pub fn read_frame(&mut self, frame: &Value, now: i64) {
        if let Some(ic) = frame["now_ic"].as_i64() {
            match told_rate(frame) {
                // Nobody knows when the rate changed, so what the clock ran on since the last reading may be wrong.
                Some(rate) if rate != self.rate => {
                    self.read = Some((ic, now));
                    self.rate = rate;
                }
                _ => self.read(ic, now),
            }
        }
        if let Some(ic) = frame["rig"]["doing"]["started_ic"].as_i64() {
            self.at_least(ic, now);
        }
    }

    /// None while nobody has said.
    #[must_use]
    pub fn at(&self, now: i64) -> Option<i64> {
        let (ic, then) = self.read?;
        Some(ic.saturating_add(now.saturating_sub(then).saturating_mul(self.rate)))
    }

    /// How many seconds it goes in a real one.
    #[must_use]
    pub fn rate(&self) -> i64 {
        self.rate
    }
}

/// How many rows the bars of so many rigs take: two rigs stand side by side.
#[must_use]
pub fn rows_of(rigs: usize) -> u16 {
    u16::try_from(rigs.div_ceil(2)).unwrap_or(0)
}

/// Draws a bar for each rig: the part that is done stands on a ground of its own.
pub fn draw(
    frame: &mut Frame<'_>,
    area: Rect,
    rigs: &[(u8, &RigDoing)],
    now_ic: Option<i64>,
    rate: i64,
    color: bool,
) {
    let across = if rigs.len() > 1 { 2 } else { 1 };
    let width = area.width.saturating_sub(across - 1) / across;
    for ((slot, doing), at) in rigs.iter().zip(0u16..) {
        let bar = Rect {
            x: area.x + (at % across) * (width + 1),
            y: area.y + at / across,
            width,
            height: 1,
        }
        .intersection(area);
        let cells = usize::from(bar.width);
        let time = doing.time_left(now_ic, rate);
        let words = format!(" Rig {slot}: {}", doing.words());
        // The time keeps its place, and long words lose their end.
        let room = cells.saturating_sub(time.chars().count() + 2);
        let words: String = words.chars().take(room).collect();
        let text = format!("{words:<room$} {time} ");
        let split = usize::from(doing.done_of(now_ic, bar.width));
        let (done, rest): (Vec<_>, Vec<_>) = text
            .chars()
            .take(cells)
            .enumerate()
            .partition(|(cell, _)| *cell < split);
        let of = |part: Vec<(usize, char)>| part.into_iter().map(|(_, c)| c).collect::<String>();
        let (full, empty) = if color {
            let ground = |ground| Style::default().fg(Color::White).bg(ground);
            (ground(Color::Blue), ground(Color::DarkGray))
        } else {
            (
                Style::default().add_modifier(Modifier::REVERSED),
                Style::default(),
            )
        };
        let line = Line::from(vec![
            Span::styled(of(done), full),
            Span::styled(of(rest), empty),
        ]);
        frame.render_widget(Paragraph::new(line), bar);
    }
}

#[cfg(test)]
mod tests;
