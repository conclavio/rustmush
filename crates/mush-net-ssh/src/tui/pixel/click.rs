//! **A click on a contact in the picture locks it** (B-357). The picture notes where it draws
//! each contact ([`ContactMarks`]), and a click looks under its own cell.

use mush_pixel::marks::ContactMarks;

use super::{CockpitCamera, PictureKind, PixelView};

/// Where the last picture drew its contacts, and where it is on the terminal.
#[derive(Debug)]
pub(super) struct Shown {
    /// Which picture it was.
    of: (PictureKind, CockpitCamera),
    /// Its top left cell, counted from 1.
    corner: (u16, u16),
    /// One terminal cell's width and height in the picture's pixels.
    cell: (f64, f64),
    marks: ContactMarks,
}

impl PixelView {
    /// Keep the marks of the picture just drawn: `size` pixels over `cells` cells from `corner`.
    pub(super) fn keep_marks(
        &mut self,
        corner: (u16, u16),
        cells: (f64, f64),
        size: (usize, usize),
    ) {
        let marks = match (self.kind, self.camera) {
            (PictureKind::Cockpit, CockpitCamera::FirstPerson) => &mut self.cockpit_fp.marks,
            (PictureKind::Cockpit, CockpitCamera::Overhead) => &mut self.overhead.marks,
            (PictureKind::Cockpit, CockpitCamera::Tactical25D) => &mut self.iso25d.marks,
            (PictureKind::Holotank, _) => &mut self.holotank_pic.marks,
            (PictureKind::SpaceCockpit, _) => &mut self.space_cockpit_pic.marks,
            _ => {
                self.clickable = None;
                return;
            }
        };
        self.clickable = Some(Shown {
            of: (self.kind, self.camera),
            corner,
            cell: (size.0 as f64 / cells.0, size.1 as f64 / cells.1),
            marks: std::mem::take(marks),
        });
    }

    /// The order that locks the contact drawn under the terminal cell `(col, row)`, both counted
    /// from 0, or `None` when none that takes a lock is there.
    pub fn lock_under(&mut self, col: u16, row: u16) -> Option<String> {
        let shown = self.clickable.as_ref()?;
        // Closed, or another picture was chosen and is not drawn yet.
        if self.shown.is_none() || shown.of != (self.kind, self.camera) {
            return None;
        }
        let (w, h) = shown.cell;
        let x = f64::from((col + 1).checked_sub(shown.corner.0)?);
        let y = f64::from((row + 1).checked_sub(shown.corner.1)?);
        let cell = (x * w, y * h, w, h);
        if self.kind == PictureKind::Cockpit {
            if self.ground_wrecked {
                return None;
            }
            let on_the_list = |name: &str| self.lock_order.iter().any(|held| held == name);
            let name = shown.marks.under(cell, on_the_list)?.to_string();
            let order = format!("LOCK {name}");
            self.lock_cursor = Some(name);
            return Some(order);
        }
        if self.space_snap.is_wrecked() || self.docking_active {
            return None;
        }
        // What `Tab` locks too: no torpedo and no rock.
        let takes_a_lock = |id: &str| {
            self.space_contacts
                .iter()
                .any(|c| c.id == id && !c.is_torpedo() && !c.is_rock())
        };
        let id = shown.marks.under(cell, takes_a_lock)?;
        Some(format!("+tac/lock {id}"))
    }
}

#[cfg(test)]
mod tests {
    use std::collections::{BTreeMap, HashMap};
    use std::time::Instant;

    use mush_pixel::caps::DeviceAttributes;
    use serde_json::{Value, json};

    use super::super::{CockpitCamera, PictureKind, PixelView};

    const COLS: u16 = 120;
    const ROWS: u16 = 40;

    fn view(kitty: bool, now: Instant) -> PixelView {
        let mut v = PixelView::new();
        v.probe_sent(now);
        if kitty {
            v.graphics_reply(true);
        } else {
            v.device_attributes(DeviceAttributes::parse("?61;4").expect("a reply"));
        }
        v
    }

    fn fixture(text: &str) -> Value {
        serde_json::from_str(text).expect("a fixture")
    }

    fn ground(kitty: bool, camera: CockpitCamera) -> PixelView {
        let now = Instant::now();
        let cockpit = fixture(include_str!(
            "../../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json"
        ));
        let map = fixture(include_str!(
            "../../../../../web/src/lib/fixtures/cockpit/arena_map.json"
        ));
        let mut v = view(kitty, now);
        assert!(v.toggle_for(PictureKind::Cockpit, now));
        v.camera = camera;
        v.observe(&cockpit, now);
        let feeds = HashMap::from([
            ("arena.cockpit".to_string(), cockpit),
            ("arena.map".to_string(), map),
        ]);
        assert!(!v.paint(&feeds, COLS, ROWS, now).is_empty());
        v
    }

    fn space(kitty: bool, kind: PictureKind, cockpit: &Value, holotank: &Value) -> PixelView {
        let now = Instant::now();
        let mut v = view(kitty, now);
        assert!(v.toggle_for(kind, now));
        v.observe_space(Some(cockpit), Some(holotank));
        let feeds = HashMap::from([
            ("space.cockpit".to_string(), cockpit.clone()),
            ("space.holotank".to_string(), holotank.clone()),
        ]);
        assert!(!v.paint(&feeds, COLS, ROWS, now).is_empty());
        v
    }

    /// Every cell of the screen that sends an order, by the order.
    fn orders(v: &mut PixelView) -> BTreeMap<String, Vec<(u16, u16)>> {
        let mut found: BTreeMap<String, Vec<(u16, u16)>> = BTreeMap::new();
        for row in 0..ROWS {
            for col in 0..COLS {
                if let Some(order) = v.lock_under(col, row) {
                    found.entry(order).or_default().push((col, row));
                }
            }
        }
        found
    }

    /// The cell in the middle of `cells`.
    fn middle(cells: &[(u16, u16)]) -> (u16, u16) {
        let (cols, rows): (Vec<u16>, Vec<u16>) = cells.iter().copied().unzip();
        let mid = |of: &[u16]| (of.iter().min().unwrap() + of.iter().max().unwrap()) / 2;
        (mid(&cols), mid(&rows))
    }

    /// B-357: each contact is where the picture has it, and the rest of the picture sends
    /// nothing. The tank is in the middle of both pictures and faces 045: BA is 450 m off on 045,
    /// RB 100 m on 270, X3 200 m on 315 and X4 600 m on 030.
    #[test]
    fn b357_a_click_locks_the_contact_under_it_from_above() {
        for camera in [CockpitCamera::Overhead, CockpitCamera::Tactical25D] {
            for kitty in [true, false] {
                let mut v = ground(kitty, camera);
                let found = orders(&mut v);
                let at = |name: &str| middle(&found[&format!("LOCK {name}")]);
                let (_, top, _, tall) = super::super::picture_area(COLS, ROWS);
                let (own_col, own_row) = (COLS / 2, top - 1 + tall / 2);
                let what = format!("{camera:?} kitty {kitty}: {found:?}");
                assert!(at("BA").0 > own_col && at("BA").1 < own_row, "{what}");
                assert!(at("X3").0 < own_col && at("X3").1 < own_row, "{what}");
                assert!(at("RB").0 < own_col, "{what}");
                if camera == CockpitCamera::Overhead {
                    assert!(at("X4").0 > own_col && at("X4").1 < at("BA").1, "{what}");
                } else {
                    // The 2.5D shows less ground: X4 is past its top edge.
                    assert!(!found.contains_key("LOCK X4"), "{what}");
                }
                let sending: usize = found.values().map(Vec::len).sum();
                assert!(sending < 200, "most of the picture is empty: {what}");
                assert_eq!(v.lock_under(COLS - 1, ROWS - 1), None, "under the picture");
            }
        }
    }

    /// The overhead's red disc, found by its color in the frame that was sent, is BA.
    #[test]
    fn b357_the_marked_cell_is_where_the_pixels_are() {
        let mut v = ground(false, CockpitCamera::Overhead);
        let (w, h) = (v.frame.width(), v.frame.height());
        let red: Vec<(usize, usize)> = (0..h)
            .flat_map(|y| (0..w).map(move |x| (x, y)))
            .filter(|&(x, y)| v.frame.get(x, y) == [230, 70, 60])
            .collect();
        let n = red.len();
        assert!(n > 0);
        let x = red.iter().map(|p| p.0).sum::<usize>() / n;
        let y = red.iter().map(|p| p.1).sum::<usize>() / n;
        let shown = v.clickable.as_ref().expect("a picture");
        let col = shown.corner.0 - 1 + (x as f64 / shown.cell.0) as u16;
        let row = shown.corner.1 - 1 + (y as f64 / shown.cell.1) as u16;
        assert_eq!(v.lock_under(col, row).as_deref(), Some("LOCK BA"));
    }

    /// In the first person BA is dead ahead, X4 15 degrees to its left, and the others are out of
    /// view. The inset in the corner shows all four.
    #[test]
    fn b357_a_click_locks_the_contact_under_it_from_the_cockpit() {
        for kitty in [true, false] {
            let mut v = ground(kitty, CockpitCamera::FirstPerson);
            let found = orders(&mut v);
            let what = format!("kitty {kitty}: {found:?}");
            let ahead = |name: &str| {
                let cells = &found[&format!("LOCK {name}")];
                let out: Vec<_> = cells.iter().copied().filter(|c| c.0 > 26).collect();
                (!out.is_empty()).then(|| middle(&out).0)
            };
            assert!(ahead("BA").is_some_and(|c| c.abs_diff(60) <= 1), "{what}");
            assert!(ahead("X4").is_some_and(|c| c.abs_diff(36) <= 2), "{what}");
            assert_eq!((ahead("RB"), ahead("X3")), (None, None), "{what}");
            assert_eq!(v.lock_under(90, 8), None, "empty ground");
        }
    }

    /// A click then `t` walks on from the contact clicked, and a wreck locks nothing.
    #[test]
    fn b357_the_lock_key_goes_on_from_the_click() {
        let mut v = ground(true, CockpitCamera::Overhead);
        let (col, row) = middle(&orders(&mut v)["LOCK X3"]);
        assert_eq!(v.lock_under(col, row).as_deref(), Some("LOCK X3"));
        let _ = v.key(super::super::Key::Char('t'), Instant::now());
        assert_eq!(v.take_orders(), ["LOCK X4"]);
        // Another camera is chosen and not drawn yet: the old picture's marks are not used.
        v.camera = CockpitCamera::FirstPerson;
        assert_eq!(v.lock_under(col, row), None);
        v.camera = CockpitCamera::Overhead;
        v.ground_wrecked = true;
        assert_eq!(v.lock_under(col, row), None);
        v.ground_wrecked = false;
        v.hide();
        assert_eq!(v.lock_under(col, row), None, "closed");
    }

    /// The bridge and the tank: the ship clicked, not the first hostile, and never a torpedo, a
    /// rock or the ship herself.
    #[test]
    fn b357_a_click_locks_the_ship_under_it_in_space() {
        let cockpit = json!({
            "yaw_deg": 0.0,
            "contacts": [
                { "id": "foe.1", "kind": "ship", "relation": "hostile", "bearing_deg": 0.0, "pitch_deg": 0.0 },
                { "id": "foe.2", "kind": "ship", "relation": "hostile", "bearing_deg": 20.0, "pitch_deg": 5.0 },
                { "id": "torp.1", "kind": "torpedo", "relation": "hostile", "bearing_deg": 20.0, "pitch_deg": 5.0 },
                { "id": "A", "kind": "rock", "bearing_deg": 10.0, "pitch_deg": -8.0 }
            ]
        });
        let holotank = json!({
            "range_km": 500.0,
            "contacts": [
                { "id": "me", "kind": "ship", "you": true, "x_km": 0.0, "y_km": 0.0, "z_km": 0.0 },
                { "id": "foe.1", "kind": "ship", "relation": "hostile", "x_km": 0.0, "y_km": 300.0, "z_km": 0.0 },
                { "id": "foe.2", "kind": "ship", "relation": "hostile", "x_km": 250.0, "y_km": -200.0, "z_km": 40.0 },
                { "id": "A", "kind": "rock", "x_km": -300.0, "y_km": 0.0, "z_km": 0.0 }
            ]
        });
        for kind in [PictureKind::SpaceCockpit, PictureKind::Holotank] {
            for kitty in [true, false] {
                let mut v = space(kitty, kind, &cockpit, &holotank);
                let found = orders(&mut v);
                let what = format!("{kind:?} kitty {kitty}: {found:?}");
                let names: Vec<&str> = found.keys().map(String::as_str).collect();
                assert_eq!(names, ["+tac/lock foe.1", "+tac/lock foe.2"], "{what}");
                let sending: usize = found.values().map(Vec::len).sum();
                assert!(sending < 200, "{what}");
                if kind == PictureKind::SpaceCockpit {
                    // 20 of the 70 degrees that 120 columns show, and 60 is straight ahead.
                    assert_eq!(v.lock_under(60, 14).as_deref(), Some(names[0]), "{what}");
                    let right = v.lock_under(94, 14 - 3);
                    assert_eq!(right.as_deref(), Some(names[1]), "{what}");
                }
                v.docking_active = true;
                assert!(orders(&mut v).is_empty(), "docking holds the lock");
            }
        }
    }
}
