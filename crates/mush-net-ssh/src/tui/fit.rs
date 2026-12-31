//! What does not fit its room. **Text that is cut says so with "…"**, a line of keys loses whole keys and never
//! the last one, which is the way out, and a window that would leave a strip of the screen behind it takes that too.

use ratatui::text::{Line, Span};

/// The most columns of the screen behind that a window covers rather than show at its sides, both together.
const STRIP: u16 = 16;

/// How wide a window is that wants `wanted` columns of `cols`.
pub(super) fn window_width(cols: u16, wanted: u16) -> u16 {
    if cols < wanted.saturating_add(STRIP) {
        cols
    } else {
        wanted
    }
}

/// `text` in at most `width` characters.
pub(super) fn cut(text: &str, width: usize) -> String {
    if text.chars().count() <= width {
        return text.to_owned();
    }
    let kept = text.chars().take(width.saturating_sub(1));
    kept.chain((width > 0).then_some('…')).collect()
}

/// `text` in just `width` characters: cut, or filled up with spaces.
pub(super) fn column(text: &str, width: usize) -> String {
    format!("{:<width$}", cut(text, width))
}

/// The same as [`cut`] for a line with styles.
pub(super) fn cut_line(line: Line<'static>, width: usize) -> Line<'static> {
    let long = |span: &Span<'static>| span.content.chars().count();
    if line.spans.iter().map(long).sum::<usize>() <= width {
        return line;
    }
    let mut left = width;
    let mut spans = Vec::new();
    for span in line.spans {
        let long = long(&span);
        // What ends just at the edge has more behind it.
        if long < left {
            left -= long;
            spans.push(span);
            continue;
        }
        let text: String = span.content.chars().take(left.saturating_sub(1)).collect();
        spans.push(Span::styled(
            text + if left > 0 { "…" } else { "" },
            span.style,
        ));
        break;
    }
    Line { spans, ..line }
}

/// A line of keys, whose entries stand two or more spaces apart, in `width` columns. The entries are in the order
/// of need, but the last is the way out and always stays.
pub(super) fn keys(line: &str, width: usize) -> String {
    if line.chars().count() <= width {
        return line.to_owned();
    }
    // Each entry with the gap behind it.
    let mut entries: Vec<&str> = Vec::new();
    let mut rest = line;
    while let Some(gap) = rest.find("  ") {
        let tail = &rest[gap..];
        let gap = gap + (tail.len() - tail.trim_start_matches([' ', '|']).len());
        entries.push(&rest[..gap]);
        rest = &rest[gap..];
    }
    let end = format!("…  {rest}");
    let mut kept = String::new();
    for entry in entries {
        if kept.chars().count() + entry.chars().count() + end.chars().count() > width {
            break;
        }
        kept.push_str(entry);
    }
    cut(&(kept + &end), width)
}

/// The whole top line of a picture in `width` columns: what draws the picture is needed least. The first span has it.
pub(super) fn status(mut line: Line<'static>, width: usize) -> Line<'static> {
    const GAP: &str = "  |  ";
    let long: usize = line.iter().map(|span| span.content.chars().count()).sum();
    if long > width
        && let Some(first) = line.spans.first_mut()
    {
        let parts = first.content.split(GAP);
        let parts = parts.filter(|part| !part.contains("drawing "));
        first.content = parts.collect::<Vec<_>>().join(GAP).into();
    }
    cut_line(line, width)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn what_is_cut_has_a_mark() {
        assert_eq!(cut("metal", 5), "metal");
        assert_eq!(cut("metals", 5), "meta…");
        assert_eq!(cut("metals", 0), "");
        let line = |parts: &[&'static str]| Line::from_iter(parts.iter().copied().map(Span::raw));
        assert_eq!(cut_line(line(&["ab", "cd"]), 4), line(&["ab", "cd"]));
        assert_eq!(cut_line(line(&["ab", "cde"]), 4), line(&["ab", "c…"]));
        assert_eq!(cut_line(line(&["ab", "cd", "e"]), 4), line(&["ab", "c…"]));
        assert_eq!(cut_line(line(&["ab"]), 0), line(&[""]));
    }

    #[test]
    fn a_line_of_keys_loses_whole_keys_and_keeps_the_way_out() {
        let line = "w: walk  |  v: view  m: trade  Esc: close";
        assert_eq!(keys(line, 41), line);
        assert_eq!(keys(line, 40), "w: walk  |  v: view  …  Esc: close");
        assert_eq!(keys(line, 33), "w: walk  |  …  Esc: close");
        assert_eq!(keys(line, 14), "…  Esc: close");
    }

    #[test]
    fn a_top_line_first_loses_what_draws_the_picture() {
        let line = || {
            Line::from_iter([
                "Bridge  |  kitty OK, drawing kitty",
                "  |  Quest: drawing lots",
            ])
        };
        assert_eq!(status(line(), 80), line());
        // The two fit one by one, and not together.
        assert_eq!(
            status(line(), 40).to_string(),
            "Bridge  |  Quest: drawing lots"
        );
        assert_eq!(status(line(), 20).to_string(), "Bridge  |  Quest: d…");
    }

    #[test]
    fn a_window_leaves_no_strip_of_the_screen_behind_it() {
        assert_eq!(window_width(120, 116), 120);
        assert_eq!(window_width(131, 116), 131);
        assert_eq!(window_width(160, 116), 116);
    }
}
