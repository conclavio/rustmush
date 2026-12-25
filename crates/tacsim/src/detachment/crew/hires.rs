//! **Who works for whom** (doc 53 unit CL.24): the people that one employer has hired, found without
//! a walk of every contract in the game.
//!
//! A contract is a typed record under the hired person's number, so nothing in the family says whom an
//! employer has. This index does, in RAM. [`fill`] reads the contracts once, at the boot, and from then
//! on the observer of [`register`] follows each change. When the boot could not read them all, each port
//! fire tries again, and until it is filled [`of`] walks the contracts.
//!
//! The observer knows both the employer that a contract had and the one that it has, so it also tells
//! them of the change ([`crate::port_jobs_feed::crew_changed`]).

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::module::{Registrar, WorldEvent, WorldEventKind};
use mush_core::{Ctx, ObjId, World};

use super::{CrewContract, CrewHandles};
use crate::port_tick::Reads;

/// The index, by employer and by hired person.
#[derive(Clone, Debug, Default)]
pub(crate) struct Hires {
    is_filled: bool,
    employer_of: BTreeMap<ObjId, ObjId>,
    by_employer: BTreeMap<ObjId, BTreeSet<ObjId>>,
}

impl Hires {
    /// `npc` works for `employer` now, or for nobody. Answers whom they worked for before.
    fn note(&mut self, npc: ObjId, employer: Option<ObjId>) -> Option<ObjId> {
        let before = match employer {
            Some(employer) => self.employer_of.insert(npc, employer),
            None => self.employer_of.remove(&npc),
        };
        if let Some(before) = before
            && let Some(hires) = self.by_employer.get_mut(&before)
        {
            hires.remove(&npc);
            if hires.is_empty() {
                self.by_employer.remove(&before);
            }
        }
        if let Some(employer) = employer {
            self.by_employer.entry(employer).or_default().insert(npc);
        }
        before
    }
}

/// Keep the index, from what the contracts' family tells of each change.
pub(super) fn register(reg: &mut Registrar<'_>) {
    reg.state(Hires::default());
    reg.subscribe(
        WorldEventKind::ActionStateChanged,
        Arc::new(|ctx: &mut Ctx<'_>, event: &WorldEvent| {
            let WorldEvent::ActionStateChanged {
                owner,
                family,
                keys,
            } = event
            else {
                return;
            };
            let Some(contracts) = ctx
                .w
                .module_state::<CrewHandles>()
                .map(|handles| handles.contracts.clone())
            else {
                return;
            };
            if owner != contracts.owner() || family != contracts.descriptor().id() {
                return;
            }
            for npc in keys.iter().filter_map(|key| key.parse().ok()).map(ObjId) {
                // A contract that does not read stays where it was, so that its employer hears so.
                let Ok(now) = ctx.action_state(&contracts, &npc) else {
                    continue;
                };
                let now = now.map(|contract| contract.employer);
                let hires = ctx.w.module_state_mut::<Hires>();
                let before = hires.and_then(|hires| hires.note(npc, now));
                crate::port_jobs_feed::crew_changed(ctx.w, before.into_iter().chain(now));
            }
        }),
    );
}

/// Read every contract into the index, once.
pub(crate) fn fill(ctx: &mut Ctx<'_>) {
    if ctx
        .w
        .module_state::<Hires>()
        .is_none_or(|hires| hires.is_filled)
    {
        return;
    }
    let (contracts, dark) = walk(ctx);
    if let Some(hires) = ctx.w.module_state_mut::<Hires>() {
        for contract in contracts {
            hires.note(contract.npc, Some(contract.employer));
        }
        hires.is_filled = !dark;
    }
}

/// Whether `npc` is under a contract, for a reader that the contracts' family refuses, such as a
/// conversation.
///
/// # Errors
///
/// The contracts are not read yet.
pub(super) fn is_hired(w: &World, npc: ObjId) -> Result<bool, String> {
    w.module_state::<Hires>()
        .filter(|hires| hires.is_filled)
        .map(|hires| hires.employer_of.contains_key(&npc))
        .ok_or_else(|| "The crew contracts are still loading.".into())
}

/// Every contract there is, and whether some of them do not read.
fn walk(ctx: &impl Reads) -> (Vec<CrewContract>, bool) {
    let Some(handles) = ctx.world().module_state::<CrewHandles>() else {
        return (Vec::new(), true);
    };
    let mut found = Vec::new();
    let whole = crate::port::census::scan(ctx, &handles.contracts, |contract| {
        found.push(contract.clone());
    });
    (found, !whole)
}

/// **The hires of `employer` that stand**, by the number of the hired, and whether some of them do
/// not read. One whose exit is owed has left, as `+sortie/contract` has it.
pub(crate) fn of(ctx: &impl Reads, employer: ObjId) -> (Vec<CrewContract>, bool) {
    let w = ctx.world();
    let (mut contracts, dark) = match (w.module_state::<Hires>(), w.module_state::<CrewHandles>()) {
        (Some(hires), Some(handles)) if hires.is_filled => {
            let mut dark = false;
            let mut found = Vec::new();
            for npc in hires.by_employer.get(&employer).into_iter().flatten() {
                match ctx.record(&handles.contracts, npc) {
                    Ok(contract) => found.extend(contract.cloned()),
                    Err(_) => dark = true,
                }
            }
            (found, dark)
        }
        _ => walk(ctx),
    };
    contracts.retain(|contract| {
        contract.employer == employer && !crate::field::crew::exit_applies(w, contract)
    });
    (contracts, dark)
}

#[cfg(test)]
mod tests {
    use super::*;

    /// The index is whole from the boot on, before the first port fire.
    #[test]
    fn the_hires_are_known_from_the_boot_on() {
        let tw = crate::port_feed_wire::test_rig::wired_world();
        assert_eq!(is_hired(tw.world(), ObjId(7)), Ok(false));
    }

    #[test]
    fn a_hired_person_is_found_under_their_employer_alone() {
        let (npc, first, second) = (ObjId(7), ObjId(1), ObjId(2));
        let mut hires = Hires::default();
        assert_eq!(hires.note(npc, Some(first)), None);
        assert_eq!(hires.note(npc, Some(second)), Some(first));
        assert_eq!(hires.by_employer.get(&first), None);
        assert_eq!(hires.by_employer.get(&second), Some(&BTreeSet::from([npc])));
        assert_eq!(hires.note(npc, None), Some(second));
        assert!(hires.by_employer.is_empty() && hires.employer_of.is_empty());
    }
}
