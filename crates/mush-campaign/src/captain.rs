//! **Whose a unit is to command** (doc 53 Q-53-36, unit CL.45b).
//!
//! A ship belongs to the owner of the content, so `perm::controls` is false for every player, also
//! for her captain. The rule for whose ship she is belongs to the ruleset, and this crate takes no
//! edge to that. So it arrives through a composition seam on
//! [`crate::CampaignModule::with_close_probe`]'s shape: the composition root hands in the ruleset's
//! own function.
//!
//! [`commands`] is asked in three places: by whoever would commit or release a unit, by the muster
//! and the seats, and by the lens, in which a committed unit's commander reads the plan.

use mush_core::{ObjId, World};

use crate::record::UnitRef;

/// The captain of a ship, or nobody: she has none now, or the unit is no ship.
pub type CaptainFn = fn(&World, ObjId) -> Option<ObjId>;

/// **The rule's seat in world state** (this module's head). Unwired, no unit has a captain.
#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct Captains(pub(crate) Option<CaptainFn>);

/// Whether `who` commands `unit` themselves: they control it, or she is a ship and they are her
/// captain.
pub(crate) fn commands(w: &World, who: ObjId, unit: UnitRef) -> bool {
    let captain = || {
        let rule = w.module_state::<Captains>()?.0?;
        rule(w, unit.0)
    };
    mush_core::perm::controls(w, who, unit.0) || captain() == Some(who)
}
