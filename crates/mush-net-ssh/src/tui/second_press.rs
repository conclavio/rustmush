//! **The second press of the terminal** (Q-53-7, doc 53 unit CL.11). The desks, the port drawer, the quest
//! dialog and the way out of the client all wait with this one. The twins are `secondPress.svelte.ts` on the
//! web and `TacSimSecondPress` in Unity.

use std::time::{Duration, Instant};

/// How long a first press waits for the second one, as on the web.
pub(super) const SECOND_PRESS: Duration = Duration::from_secs(8);

/// A clock that tells when the wait is over: the desks count the server's seconds.
pub(super) trait Clock: Copy + PartialOrd {
    fn after_the_wait(self) -> Self;
}

impl Clock for Instant {
    fn after_the_wait(self) -> Self {
        self.checked_add(SECOND_PRESS).unwrap_or(self)
    }
}

impl Clock for i64 {
    fn after_the_wait(self) -> Self {
        self.saturating_add_unsigned(SECOND_PRESS.as_secs())
    }
}

/// What waits for its second press, and until when. `P` holds what goes out and all that the player was told of
/// it: when any of that is another, the press is a first one again.
#[derive(Clone, Debug)]
pub(super) struct SecondPress<P, T>(Option<(P, T)>);

impl<P, T> Default for SecondPress<P, T> {
    fn default() -> Self {
        SecondPress(None)
    }
}

impl<P: PartialEq, T: Clock> SecondPress<P, T> {
    pub(super) fn wait(&mut self, press: P, now: T) {
        self.0 = Some((press, now.after_the_wait()));
    }

    /// What waits, also when its time is over and nobody has dropped it yet.
    pub(super) fn waiting(&self) -> Option<&P> {
        self.0.as_ref().map(|(press, _)| press)
    }

    /// Whether the next press of `press` sends it.
    pub(super) fn is_armed(&self, press: &P, now: T) -> bool {
        matches!(&self.0, Some((waits, until)) if waits == press && now < *until)
    }

    /// The same, and nothing waits any more.
    pub(super) fn is_second(&mut self, press: &P, now: T) -> bool {
        let second = self.is_armed(press, now);
        self.disarm();
        second
    }

    pub(super) fn disarm(&mut self) {
        self.0 = None;
    }
}

#[cfg(test)]
impl<P> SecondPress<P, Instant> {
    /// This much of the wait is over, for a test.
    pub(super) fn waited(&mut self, time: Duration) {
        let (_, until) = self.0.as_mut().unwrap();
        *until = until.checked_sub(time).unwrap();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_press_waits_for_eight_seconds_and_for_itself_alone() {
        let mut twice = SecondPress::default();
        assert!(!twice.is_second(&"a", 100_i64));
        twice.wait("a", 100);
        assert!(twice.is_armed(&"a", 107) && !twice.is_armed(&"a", 108));
        assert!(!twice.is_second(&"b", 101), "another act");
        assert!(!twice.is_second(&"a", 101), "it was dropped");
        twice.wait("a", 100);
        assert!(twice.is_second(&"a", 101));
        assert!(!twice.is_second(&"a", 101), "it goes out once");
    }

    /// A second flag of a window's own would forget the time, or what was told.
    #[test]
    fn no_other_file_keeps_a_flag_of_its_own() {
        let dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("src/tui");
        let mut own = Vec::new();
        let mut dirs = vec![dir];
        while let Some(dir) = dirs.pop() {
            for entry in std::fs::read_dir(dir).unwrap() {
                let path = entry.unwrap().path();
                if path.is_dir() {
                    dirs.push(path);
                } else if !path.ends_with("second_press.rs") {
                    let source = std::fs::read_to_string(&path).unwrap_or_default();
                    let flags = source.lines().map(str::trim).filter(|line| {
                        let field = line.trim_start_matches("pub ");
                        ["armed", "confirm_"]
                            .iter()
                            .any(|name| field.starts_with(name))
                            && [": bool,", ": Option<("].iter().any(|ty| line.contains(ty))
                    });
                    // What a row of a desk needs, and no state.
                    own.extend(
                        flags
                            .filter(|line| *line != "pub confirm_required: bool,")
                            .map(|line| format!("{}: {line}", path.display())),
                    );
                }
            }
        }
        assert!(own.is_empty(), "{own:?}");
    }
}
