//! **Where a picture drew its contacts**: a picture notes the box of each contact as it draws it,
//! so a renderer with a mouse can say which contact a click is on (B-357). The boxes are in the
//! picture's own pixels, and they are those of the last picture drawn.

use crate::raycast::{FOG_STEPS, MARK_FAR_PX, SpriteAt, fog_step};

/// A box in a picture's pixels: left, top, width, height.
pub type Area = (f64, f64, f64, f64);

fn middle((x, y, w, h): Area) -> (f64, f64) {
    (x + w / 2.0, y + h / 2.0)
}

fn holds((x, y, w, h): Area, (px, py): (f64, f64)) -> bool {
    px >= x && px < x + w && py >= y && py < y + h
}

/// What two boxes share, or `None` when they are apart.
fn shared(a: Area, b: Area) -> Option<Area> {
    let (x0, y0) = (a.0.max(b.0), a.1.max(b.1));
    let (x1, y1) = ((a.0 + a.2).min(b.0 + b.2), (a.1 + a.3).min(b.1 + b.3));
    (x1 > x0 && y1 > y0).then_some((x0, y0, x1 - x0, y1 - y0))
}

/// The contacts of one picture and the panels drawn over them, first drawn first. The ground's
/// pictures name a contact by its designator, and space's by its id.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct ContactMarks {
    /// A contact by name, or a panel (`None`), which hides what was drawn before it.
    drawn: Vec<(Option<String>, Area)>,
}

impl ContactMarks {
    /// Forget every mark: a new picture starts.
    pub(crate) fn clear(&mut self) {
        self.drawn.clear();
    }

    /// A contact drawn in `area`.
    pub(crate) fn contact(&mut self, name: &str, area: Area) {
        self.drawn.push((Some(name.to_owned()), area));
    }

    /// A contact drawn `half` pixels each way about the pixel `(x, y)`.
    pub(crate) fn about(&mut self, name: &str, (x, y): (i64, i64), half: i64) {
        let side = (2 * half + 1) as f64;
        self.contact(name, ((x - half) as f64, (y - half) as f64, side, side));
    }

    /// A panel drawn over the picture: what it covers is not under a click.
    pub(crate) fn panel(&mut self, (x, y, w, h): (i64, i64, i64, i64)) {
        self.drawn
            .push((None, (x as f64, y as f64, w as f64, h as f64)));
    }

    /// A small picture drawn over this one in `rect`, with its own contacts.
    pub(crate) fn inset(&mut self, inset: &ContactMarks, rect: (i64, i64, i64, i64)) {
        self.panel(rect);
        let (x, y) = (rect.0 as f64, rect.1 as f64);
        let whole = (0.0, 0.0, rect.2 as f64, rect.3 as f64);
        for (name, area) in &inset.drawn {
            if let Some((ax, ay, w, h)) = shared(*area, whole) {
                self.drawn.push((name.clone(), (x + ax, y + ay, w, h)));
            }
        }
    }

    /// The first-person picture's contacts as it placed them, the farthest drawn first. A small
    /// or fogged one is bracketed, and the bracket is its box.
    pub(crate) fn sprites(&mut self, mut placed: Vec<(&str, SpriteAt)>) {
        placed.sort_by(|a, b| b.1.depth.total_cmp(&a.1.depth));
        for (name, at) in placed {
            let faint = at.height < MARK_FAR_PX || fog_step(at.fog_depth) >= FOG_STEPS * 2 / 3;
            let least = if faint { MARK_FAR_PX } else { 0.0 };
            let (w, h) = (at.width.max(least), at.height.max(least));
            let (x, y) = (at.screenx - w / 2.0, at.bottom - at.height / 2.0 - h / 2.0);
            self.contact(name, (x.into(), y.into(), w.into(), h.into()));
        }
    }

    /// **The contact drawn under `cell`**, a terminal cell's box in this picture, among those
    /// `wanted`: the one on top at the cell's middle, else the nearest to it that the cell
    /// touches. `None` when no such contact is there.
    #[must_use]
    pub fn under(&self, cell: Area, wanted: impl Fn(&str) -> bool) -> Option<&str> {
        let at = middle(cell);
        let first = self
            .drawn
            .iter()
            .rposition(|(name, area)| name.is_none() && holds(*area, at))
            .unwrap_or(0);
        let mut nearest: Option<(f64, &str)> = None;
        for (name, area) in self.drawn.iter().skip(first).rev() {
            let Some(name) = name.as_deref().filter(|name| wanted(name)) else {
                continue;
            };
            if holds(*area, at) {
                return Some(name);
            }
            if shared(*area, cell).is_none() {
                continue;
            }
            let (x, y) = middle(*area);
            let (dx, dy) = (x - at.0, y - at.1);
            let far = dx * dx + dy * dy;
            if nearest.is_none_or(|(least, _)| far < least) {
                nearest = Some((far, name));
            }
        }
        nearest.map(|(_, name)| name)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const CELL: Area = (100.0, 100.0, 8.0, 16.0);

    #[test]
    fn a_cell_finds_the_contact_on_top_then_the_nearest_it_touches() {
        let mut marks = ContactMarks::default();
        assert_eq!(marks.under(CELL, |_| true), None);
        marks.contact("FAR", (0.0, 0.0, 400.0, 400.0));
        marks.contact("NEAR", (90.0, 90.0, 40.0, 40.0));
        assert_eq!(marks.under(CELL, |_| true), Some("NEAR"));
        assert_eq!(marks.under(CELL, |name| name != "NEAR"), Some("FAR"));
        assert_eq!(marks.under((500.0, 0.0, 8.0, 16.0), |_| true), None);

        let mut small = ContactMarks::default();
        small.about("A", (101, 101), 1);
        small.about("B", (106, 113), 1);
        small.about("C", (120, 108), 3);
        assert_eq!(small.under(CELL, |_| true), Some("B"));
        assert_eq!(small.under(CELL, |name| name == "C"), None);
    }

    #[test]
    fn a_panel_hides_what_is_under_it_and_an_inset_shows_its_own() {
        let mut marks = ContactMarks::default();
        marks.contact("UNDER", (90.0, 90.0, 40.0, 40.0));
        marks.panel((0, 0, 200, 200));
        assert_eq!(marks.under(CELL, |_| true), None);

        let mut inset = ContactMarks::default();
        inset.about("IN", (54, 58), 1);
        inset.about("OUTSIDE", (250, 58), 1);
        marks.inset(&inset, (50, 50, 100, 100));
        assert_eq!(marks.under(CELL, |_| true), Some("IN"));
        assert_eq!(marks.under((296.0, 100.0, 8.0, 16.0), |_| true), None);
    }
}
