//! **One unit's score** (doc 53 unit CL.16; Q-53-19): shots, hits and kills, counted by the
//! server alone. Every client prints what it is sent and counts nothing itself.
//!
//! * a **shot** counts when its round comes down, `hit` or `miss`; one still in the air does not;
//! * a **hit** counts for every round that lands on the other side;
//! * a **kill** counts for the one unit whose round destroyed a unit of the other side.
//!
//! The rule is read in two places, because the two readers may know different things.
//!
//! **While the match runs**, [`UnitState::score`](crate::arena::state::UnitState::score) is
//! counted where the shooter's own notices are staged, and it holds no more than those said:
//! `Hit.`, `Miss.` and `Target destroyed.` are the shooter's to read whether or not their
//! sensors hold the target. What they are *not* told is whose side an unidentified target is
//! on. So a round on one's own side is left out only when the shooter's own platform reads that
//! contact as friendly ([`Arena::reads_friendly`]). Any other hit or kill is counted, for a
//! count that stood still after `Hit.` would say that the target was a friend.
//!
//! **After the match** nothing is hidden: the replay counts off the whole tape and leaves every
//! round on one's own side out (`crate::match_::replay::ReplayFold`). The two differ only by
//! rounds that landed on a friend whom the shooter had not told apart.

use mush_core::ObjId;
use serde::{Deserialize, Serialize};

use crate::arena::state::Arena;

/// One unit's shots, hits and kills (this module's head).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Score {
    /// Rounds that came down.
    pub shots: u32,
    /// Those that landed on the other side.
    pub hits: u32,
    /// Units of the other side that they destroyed.
    pub kills: u32,
}

impl Score {
    /// Whether nothing is counted yet.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        *self == Score::default()
    }

    /// One round came down; `hit` when it landed on the other side.
    pub fn shot(&mut self, hit: bool) {
        self.shots = self.shots.saturating_add(1);
        self.hits = self.hits.saturating_add(u32::from(hit));
    }

    /// One unit of the other side destroyed.
    pub fn kill(&mut self) {
        self.kills = self.kills.saturating_add(1);
    }

    /// The two together: a side's score is its units'.
    #[must_use]
    pub fn plus(self, other: Score) -> Score {
        Score {
            shots: self.shots.saturating_add(other.shots),
            hits: self.hits.saturating_add(other.hits),
            kills: self.kills.saturating_add(other.kills),
        }
    }
}

impl Arena {
    /// A round of `shooter`'s came down on `target`: counted as its shooter is told of it.
    pub(super) fn count_shot(&mut self, shooter: ObjId, target: ObjId, landed: bool) {
        let hit = landed && !self.reads_friendly(shooter, target);
        if let Some(state) = self.unit_mut(shooter) {
            state.score.shot(hit);
        }
    }

    /// A round of `shooter`'s destroyed `target`: likewise.
    pub(super) fn count_kill(&mut self, shooter: ObjId, target: ObjId) {
        if !self.reads_friendly(shooter, target)
            && let Some(state) = self.unit_mut(shooter)
        {
            state.score.kill();
        }
    }

    /// **Whether `viewer`'s own platform reads `target` as friendly now**: the relation that its
    /// frame carries for the contact. False for a target that it does not hold, or has not told
    /// apart.
    fn reads_friendly(&self, viewer: ObjId, target: ObjId) -> bool {
        let Some(state) = self.unit(viewer) else {
            return false;
        };
        self.contacts
            .id_of(viewer, target)
            .and_then(|id| self.contacts.get(viewer, id))
            .is_some_and(|held| {
                self.relations
                    .of_class(state.team, held.class)
                    .is_friendly()
            })
    }
}
