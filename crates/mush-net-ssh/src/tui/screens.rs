#![cfg(test)]
//! Every screen of the terminal client against the recorded server, for the pictures of
//! `scripts/screens/run.mjs`. `docs/interface/09-screens.md` says how they are taken.
//!
//! A test draws the client into a buffer. [`take_the_pictures`] writes those buffers out with their
//! colors, and `web/screens/terminal.mjs` makes pictures of them.

mod captures;
mod stage;
mod whole;

use std::collections::BTreeSet;
use std::panic::{AssertUnwindSafe, catch_unwind};

use ratatui::buffer::{Buffer, Cell};
use ratatui::layout::Position;
use ratatui::style::Modifier;
use serde_json::{Value, json};

use captures::captures;
use stage::Stage;

/// The smallest terminal that a screen is laid out for, and a usual one.
const SIZES: [(u16, u16); 2] = [(120, 36), (160, 50)];

fn parse_sizes(raw: Option<&str>) -> Vec<(u16, u16)> {
    let mut parsed = Vec::new();
    if let Some(raw) = raw {
        for token in raw.split(|c: char| c == ',' || c == ';' || c.is_whitespace()) {
            let trimmed = token.trim();
            if trimmed.is_empty() {
                continue;
            }
            if let Some((w, h)) = trimmed.split_once('x').or_else(|| trimmed.split_once('X'))
                && let (Ok(w), Ok(h)) = (w.parse::<u16>(), h.parse::<u16>())
                && (40..=400).contains(&w)
                && (12..=200).contains(&h)
            {
                let pair = (w, h);
                if !parsed.contains(&pair) {
                    parsed.push(pair);
                }
            }
        }
    }
    if parsed.is_empty() {
        parsed.extend_from_slice(&SIZES);
    }
    parsed
}

fn plain_lines(buffer: &Buffer) -> Vec<String> {
    (0..buffer.area.height)
        .map(|y| {
            let mut line = String::with_capacity(buffer.area.width as usize);
            for x in 0..buffer.area.width {
                line.push_str(buffer[(x, y)].symbol());
            }
            line.trim_end_matches(' ').to_owned()
        })
        .collect()
}

/// The run of cells that begins at `x`: its place, its text, its two colors and its styles.
/// Whatever is not plain ASCII stands alone, because the font of the picture may draw it wider or narrower.
fn run(x: u16, cell: &Cell) -> Value {
    let styles = [
        (Modifier::BOLD, 'b'),
        (Modifier::DIM, 'd'),
        (Modifier::ITALIC, 'i'),
        (Modifier::UNDERLINED, 'u'),
        (Modifier::REVERSED, 'r'),
    ];
    let styles = styles
        .iter()
        .filter(|(style, _)| cell.modifier.contains(*style));
    let styles: String = styles.map(|(_, letter)| letter).collect();
    json!([
        x,
        cell.symbol(),
        cell.fg.to_string(),
        cell.bg.to_string(),
        styles
    ])
}

fn rows(buffer: &Buffer) -> Vec<Vec<Value>> {
    let row = |y| {
        let mut runs: Vec<Value> = Vec::new();
        let mut before: Option<&Cell> = None;
        for x in 0..buffer.area.width {
            let cell = &buffer[(x, y)];
            let goes_on = before.is_some_and(|before| {
                before.symbol().is_ascii()
                    && cell.symbol().is_ascii()
                    && (before.fg, before.bg, before.modifier) == (cell.fg, cell.bg, cell.modifier)
            });
            match runs.last_mut().filter(|_| goes_on) {
                Some(last) => {
                    let text = last[1].as_str().unwrap_or_default().to_owned();
                    last[1] = json!(text + cell.symbol());
                }
                None => runs.push(run(x, cell)),
            }
            before = Some(cell);
        }
        runs
    };
    (0..buffer.area.height).map(row).collect()
}

/// What a panic said.
fn words(panic: &(dyn std::any::Any + Send)) -> String {
    let text = panic.downcast_ref::<String>().cloned();
    text.or_else(|| panic.downcast_ref::<&str>().map(|&text| text.to_owned()))
        .unwrap_or_else(|| "it panicked".to_owned())
}

#[test]
#[ignore = "writes the screens to SCREENS_OUT, for scripts/screens/run.mjs"]
fn take_the_pictures() {
    let out = std::env::var("SCREENS_OUT").expect("SCREENS_OUT names a file");
    let wanted = std::env::var("SCREENS_IDS").expect("SCREENS_IDS names the screens");
    let wanted: BTreeSet<&str> = wanted.split(',').filter(|s| !s.is_empty()).collect();
    let sizes = parse_sizes(std::env::var("SCREENS_SIZES").ok().as_deref());
    let include_studio_state = matches!(
        std::env::var("SCREENS_STUDIO_STATE").ok().as_deref(),
        Some("1" | "true" | "TRUE")
    );
    let mut taken = Vec::new();
    for capture in captures()
        .iter()
        .filter(|it| wanted.is_empty() || wanted.contains(it.id))
    {
        for &(width, height) in &sizes {
            let size = format!("{width}x{height}");
            let mut row =
                json!({ "id": capture.id, "size": size, "width": width, "height": height });
            // One that fails does not stop the others.
            let open = || {
                let mut stage = Stage::open(capture, width, height);
                let painted = stage.paint();
                let picture = stage.picture();
                let state = include_studio_state
                    .then(|| stage.server.app.export_studio_snapshot());
                (painted, picture, state)
            };
            match catch_unwind(AssertUnwindSafe(open)) {
                Ok(((buffer, cursor), picture, state)) => {
                    row["picture"] = json!(picture);
                    row["rows"] = json!(rows(&buffer));
                    row["cursor"] = json!(cursor.map(|Position { x, y }| [x, y]));
                    if include_studio_state {
                        row["lines"] = json!(plain_lines(&buffer));
                        row["room"] = json!(capture.room);
                        row["says"] = json!(capture.says);
                        if let Some(state) = state {
                            row["state"] = state;
                        }
                    }
                }
                Err(panic) => row["why"] = json!(words(&*panic)),
            }
            taken.push(row);
        }
    }
    std::fs::write(&out, json!(taken).to_string()).expect(&out);
}

#[test]
fn parse_sizes_supports_custom_and_defaults() {
    assert_eq!(parse_sizes(None), vec![(120, 36), (160, 50)]);
    assert_eq!(parse_sizes(Some("160x50")), vec![(160, 50)]);
    assert_eq!(
        parse_sizes(Some("140x42, 120x36, 140x42")),
        vec![(140, 42), (120, 36)]
    );
    assert_eq!(parse_sizes(Some("invalid")), vec![(120, 36), (160, 50)]);
}

#[test]
fn the_terminal_has_a_capture_of_each_screen_that_the_list_says_and_of_no_other() {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../docs/interface/screens.json"
    );
    let list = std::fs::read_to_string(path).expect(path);
    let list: Vec<Value> = serde_json::from_str(&list).expect(path);
    let has = |row: &&Value| row["clients"]["terminal"] == true;
    let listed = list
        .iter()
        .filter(has)
        .map(|row| row["id"].as_str().expect("an id"));
    let mut listed: Vec<&str> = listed.collect();
    let mut taken: Vec<&str> = captures().iter().map(|it| it.id).collect();
    listed.sort_unstable();
    taken.sort_unstable();
    assert_eq!(taken, listed);
}

#[test]
fn a_row_keeps_its_colors_and_styles_and_a_line_of_a_box_stands_alone() {
    use ratatui::style::{Color, Style};
    let mut buffer = Buffer::empty(ratatui::layout::Rect::new(0, 0, 6, 1));
    let style = Style::default().fg(Color::Yellow).bg(Color::Rgb(1, 2, 3));
    buffer.set_string(0, 0, "│ab", style.add_modifier(Modifier::BOLD));
    let expected = json!([
        [0, "│", "Yellow", "#010203", "b"],
        [1, "ab", "Yellow", "#010203", "b"],
        [3, "   ", "Reset", "Reset", ""],
    ]);
    assert_eq!(json!(rows(&buffer)[0]), expected);
}
