//! **The pad of a landing site**: what the terminal knows of the player's ship, the next act of the mining quest while
//! she stands on a pad, and the words at the lock, which is sealed there. The tracker, the action bar, the palette, the
//! status line, the walk and the quarry all read them here. The twin of the web is `tacsim/pad.ts`.

use std::collections::BTreeMap;

use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;
use super::quests::QuestSurfaceMiningStatus;

/// Where the ship is.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ShipAt {
    Station,
    Pad,
    /// Between them.
    Way,
}

/// What a rig does, and the last act that it is known to have ended. `line` is the server's own, with the time.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
struct RigWork {
    act: Option<String>,
    last: Option<String>,
    line: String,
}

/// A row of the ground around the rig.
#[derive(Clone, Debug, PartialEq, Eq)]
struct Reading {
    target: String,
    family: String,
    /// From `lean`, or nothing for a word that the terminal does not know.
    grade: usize,
    m: i64,
}

impl Reading {
    fn is_pocket(&self) -> bool {
        self.target.ends_with(|c: char| c.is_ascii_digit())
    }

    /// Whether the rig stands at it: within one cell of a pocket, or four of the middle of a field.
    fn is_here(&self) -> bool {
        self.m <= if self.is_pocket() { 10 } else { 40 }
    }
}

/// What the server has said of the player's ship. No quest frame holds it.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct QuestShip {
    /// `None` until a room has said.
    pub at: Option<ShipAt>,
    /// Each rig that is known, in the words of `tv.status`: `bay`, `out`, `held` or `parked`.
    rigs: BTreeMap<u8, String>,
    /// The room has named every rig of the ship, so one that is not known is not aboard.
    rigs_named: bool,
    work: BTreeMap<u8, RigWork>,
    readings: Option<Vec<Reading>>,
}

/// The next act on a pad. While a rig works there is only the line.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct PadStep {
    pub label: String,
    pub command: Option<String>,
    pub line: String,
    /// She flies home, which is done from the bridge.
    pub home: bool,
}

impl PadStep {
    /// The label with its command, the line, or both.
    #[must_use]
    pub fn words(&self) -> String {
        let act = self
            .command
            .as_ref()
            .map(|command| format!("{} ({command})", self.label));
        let line = Some(self.line.clone()).filter(|line| !line.is_empty());
        act.into_iter().chain(line).collect::<Vec<_>>().join(" — ")
    }
}

fn slot_of(rig: &Value) -> Option<u8> {
    let slot = rig.get("slot").and_then(Value::as_u64)?;
    u8::try_from(slot).ok()
}

fn cell_of(row: &Value) -> Option<(i64, i64)> {
    let cell = row.get("cell")?;
    Some((cell.get(0)?.as_i64()?, cell.get(1)?.as_i64()?))
}

impl QuestShip {
    /// Reads from a room where the player's ship is and which rigs she has.
    pub fn observe_room(&mut self, aboard: bool, room: Option<&Value>) {
        let word = |key: &str| room.and_then(|room| room.get(key));
        let says = |key: &str| word(key).and_then(Value::as_bool);
        let at = if !aboard {
            ShipAt::Station
        } else if says("settled_pad") == Some(true) {
            ShipAt::Pad
        } else if says("docked") == Some(false) {
            ShipAt::Way
        } else {
            ShipAt::Station
        };
        self.move_to(at);
        let rigs = word("rigs").and_then(Value::as_array);
        self.rigs_named = rigs.is_some();
        // Ashore nobody says where the rigs are, and one that was out still is.
        if aboard {
            self.rigs.clear();
            for rig in rigs.into_iter().flatten() {
                self.put_rig(rig);
            }
        }
    }

    /// She is `at` now. The rigs that are known stay, so this is also for words that do not name them.
    pub fn move_to(&mut self, at: ShipAt) {
        if self.at != Some(at) {
            self.readings = None;
            self.work.clear();
        }
        self.at = Some(at);
    }

    fn put_rig(&mut self, rig: &Value) -> Option<u8> {
        let slot = slot_of(rig)?;
        let state = rig.get("state").and_then(Value::as_str).unwrap_or("bay");
        self.rigs.insert(slot, state.to_owned());
        Some(slot)
    }

    /// Reads where a rig is from a `tv.status` keyframe. The server sends one only when a rig changes.
    pub fn observe_rig_status(&mut self, data: &Value) {
        if let Some(rig) = data.get("rig")
            && let Some(slot) = self.put_rig(rig)
        {
            self.put_work(slot, rig, String::new());
        }
    }

    fn put_work(&mut self, slot: u8, rig: &Value, line: String) {
        let act = rig.pointer("/act/kind").and_then(Value::as_str);
        let act = act.or_else(|| rig.get("run").filter(|run| run.is_object()).map(|_| "mine"));
        let work = self.work.entry(slot).or_default();
        if !line.is_empty() || act != work.act.as_deref() {
            work.line = line;
        }
        work.act = act.map(sanitize);
        if work.act.is_some() {
            work.last.clone_from(&work.act);
        }
    }

    /// Reads the ground around the rigs from a `site.map` frame. A map of another ore than `family` says only what the
    /// rigs do.
    pub fn observe_site(&mut self, frame: &Value, family: Option<&str>) {
        let rows = |key: &str| {
            let rows = frame.get("site").and_then(|site| site.get(key));
            rows.and_then(Value::as_array)
                .map_or(&[][..], Vec::as_slice)
        };
        if !frame.get("site").is_some_and(Value::is_object) {
            return;
        }
        let text = |row: &Value, key: &str| {
            sanitize(row.get(key).and_then(Value::as_str).unwrap_or_default())
        };
        for rig in rows("rigs") {
            if let Some(slot) = slot_of(rig) {
                self.put_work(slot, rig, text(rig, "line"));
            }
        }
        if family.is_none() || frame.pointer("/site/family_word").and_then(Value::as_str) != family
        {
            return;
        }
        // The map of the whole site counts from the pad. What counts here is how far the rig is.
        let out = |rig: &&Value| {
            slot_of(rig).is_some_and(|slot| self.rigs.get(&slot).is_some_and(|it| it == "out"))
        };
        let rig = rows("rigs").iter().find(out).and_then(cell_of);
        let readings = rows("readings").iter().filter_map(|row| {
            let grade = row.get("grade").and_then(Value::as_str).unwrap_or_default();
            let target = text(row, "target");
            if grade == "barren" || target.is_empty() {
                return None;
            }
            let m = rig.zip(cell_of(row)).map(|((x, y), (to_x, to_y))| {
                10 * x
                    .abs_diff(to_x)
                    .max(y.abs_diff(to_y))
                    .min(100_000)
                    .cast_signed()
            });
            let grades = ["lean", "fair", "rich"];
            Some(Reading {
                target,
                family: text(row, "family"),
                grade: grades
                    .iter()
                    .position(|it| *it == grade)
                    .map_or(0, |at| at + 1),
                m: m.or_else(|| row.get("m").and_then(Value::as_i64))
                    .unwrap_or(0),
            })
        });
        self.readings = Some(readings.collect());
    }

    /// The next act on a pad needs a map of the ground, and none has come yet.
    #[must_use]
    pub fn needs_map(&self) -> bool {
        self.at == Some(ShipAt::Pad) && self.readings.is_none()
    }

    /// The bay is known to hold no rig, and none is out.
    #[must_use]
    pub fn has_no_rig(&self) -> bool {
        self.rigs_named && self.rigs.is_empty()
    }

    /// The slot of the rig to bring home. A parked one cannot drive, so it comes after each that is out.
    #[must_use]
    pub fn rig_to_recover(&self) -> Option<u8> {
        let first = |out: bool| {
            let mut rigs = self.rigs.iter();
            rigs.find(|(_, state)| *state != "bay" && (*state == "out") == out)
        };
        first(true).or_else(|| first(false)).map(|(slot, _)| *slot)
    }

    /// The rule of the pad: the first line that fits wins.
    #[must_use]
    pub fn pad_step(&self, quest: &QuestSurfaceMiningStatus) -> Option<PadStep> {
        if self.at != Some(ShipAt::Pad) || !quest.has_mine_step {
            return None;
        }
        let of = |state: &str| {
            let mut rigs = self.rigs.iter();
            rigs.find(|(_, it)| *it == state).map(|(slot, _)| *slot)
        };
        let away = self.rig_to_recover();
        let n = away
            .filter(|_| quest.mine_done)
            .or_else(|| of("out"))
            .or_else(|| of("bay"))
            .or(away)
            .unwrap_or(1);
        let work = self.work.get(&n);
        let go = |label: &str, act: &str| {
            Some(PadStep {
                label: label.to_owned(),
                command: Some(format!("+tv/{n} {act} go")),
                ..PadStep::default()
            })
        };
        let home = |label: &str, line: &str| {
            Some(PadStep {
                label: label.to_owned(),
                command: Some("+ship/plan ceres".to_owned()),
                line: line.to_owned(),
                home: true,
            })
        };
        if self.has_no_rig() && !quest.mine_done {
            let line = "No rig aboard. Lease one in the Exchange Hall at Ceres.";
            return home("Fly Home for a Rig", line);
        }
        if let Some(work) = work
            && let Some(act) = &work.act
        {
            let line = Some(work.line.clone()).filter(|line| !line.is_empty());
            return Some(PadStep {
                line: line.unwrap_or_else(|| format!("Rig {n}: {act}.")),
                ..PadStep::default()
            });
        }
        if quest.mine_done {
            return match away {
                Some(_) => go("Recover Rig", "recover"),
                None => home("Fly Home", ""),
            };
        }
        if !quest.scan_done {
            let in_bay = self.rigs.get(&n).is_some_and(|state| state == "bay");
            let label = if in_bay {
                "Launch and Scan"
            } else {
                "Scan Site"
            };
            return go(label, "scan");
        }
        let Some(readings) = &self.readings else {
            return go("Sound Pockets", "sound");
        };
        let family = &quest.recommended_family;
        let title = family[..1].to_ascii_uppercase() + &family[1..];
        let drove = work.is_some_and(|work| work.last.as_deref() == Some("drive"));
        let ore = readings.iter().filter(|row| row.family == *family);
        if !quest.sound_done {
            let best = ore.min_by_key(|row| (std::cmp::Reverse(row.grade), row.m));
            return match best {
                Some(best) if best.is_here() => go("Sound Pockets", "sound"),
                Some(best) => go(
                    &format!("Drive to {title}"),
                    &format!("drive {}", best.target),
                ),
                None if drove => go("Scan Site", "scan"),
                None => go("Drive On and Scan", "drive ne 300"),
            };
        }
        match ore.filter(|row| row.is_pocket()).min_by_key(|row| row.m) {
            Some(it) if it.is_here() => go(&format!("Mine {title}"), &format!("mine {family} 1")),
            Some(it) => go(
                &format!("Drive to {}", it.target),
                &format!("drive {}", it.target),
            ),
            None if drove => go("Sound Pockets", "sound"),
            None => go("Drive On and Sound", "drive ne 300"),
        }
    }
}

/// The short reason on a key that would lead ashore.
pub const PAD_LOCK_REASON: &str = "ON A PAD: LOCK SEALED";

/// What the lock says on a pad: its title, and the line below it.
#[must_use]
pub fn sealed_lock(port: &str, has_bay: bool) -> (&'static str, String) {
    let bay = if has_bay {
        " Work the rig from the vehicle bay."
    } else {
        ""
    };
    (
        "Outer lock sealed",
        format!("You are on the pad at {port}. The crew stays aboard.{bay}"),
    )
}

#[cfg(test)]
pub(super) mod tests;
