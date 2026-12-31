//! The [`ContentModule`] — the latch slot, the composed appliers, and the first-boot
//! apply of whatever packs the composition root shipped (plan §3.1; doc 14 §3.1).
//!
//! ## Where it sits in the roster
//!
//! **Last.** Its boot pass applies packs whose entries are made by *other* modules'
//! appliers — an NPC entry writes a lore pool into the NPC host's RAM slot, a room
//! entry writes an atlas record into the atlas's — and `on_world_loaded` runs in list
//! order, so every owner must have hydrated its own slot before this pass runs or the
//! owner's boot would overwrite what the pass wrote. Registration order does not
//! matter to it: it registers one state slot and one nothing else.
//!
//! ## What boot does, and does not
//!
//! - A shipped pack with **no latch at all** is applied. That is the first boot of a
//!   fresh world, and only that.
//! - A shipped pack whose latch is **retired** is left retired: staff removed it on
//!   purpose, and a restart is not a staff act.
//! - A shipped pack whose latch holds an **older version** is left alone and logged:
//!   `@atlas/pack plan` shows the diff, and a staffer applies it. A restart never
//!   rewrites a lot underneath its players.
//! - A composition may explicitly defer a new pack until staff upgrade its active
//!   dependencies. Earlier explicitly deferred boot packs may also wait; all other dependency
//!   failures still refuse boot. This never upgrades a dependency implicitly.
//! - A latch that is **newer** than the shipped pack is a trial that staff published in the studio.
//!   It stays, and a new pack that pins the shipped version is applied over it.
//! - A latch at the **same** version with another text is left alone too, with a warning.
//! - A first-boot pack that will not apply, or stops with an entry anomaly,
//!   **fails boot** with the pack and cause (16c cut L, T-85). The host does not
//!   persist boot output or open listeners after that failure. This supersedes
//!   doc 14 §3.1's minimal-world fallback for automatic first-boot packs; manual
//!   applies still latch their partial progress honestly.
//! - **No call leaves the world task.** Applying a pack is a pure function of the pack
//!   and the world; nothing here can reach a provider (P9).

use mush_core::module::{GameModule, ModError, ModuleBootData, ModuleCtx, Registrar};
use mush_core::{CanonicalId, CommandCompatibility, Ctx};
use std::collections::{BTreeMap, BTreeSet};

use crate::apply::{Appliers, ApplyError, ApplyReport, apply};
use crate::latch::{Applied, Latches, NS};
use crate::pack::{Pack, PackRequirement, in_load_order};

/// The content module's state slot: the latches this world holds and the appliers the
/// composition root registered.
#[derive(Clone, Debug, Default)]
pub struct ContentState {
    /// The latch per applied pack.
    pub latches: Latches,
    /// Every entry kind's owner.
    pub appliers: Appliers,
}

/// The content [`GameModule`].
#[derive(Debug, Default)]
pub struct ContentModule {
    appliers: Appliers,
    boot_packs: Vec<Pack>,
    wait_for_upgrades: BTreeSet<CanonicalId>,
}

impl ContentModule {
    /// A module with no appliers and nothing to apply at boot.
    #[must_use]
    pub fn new() -> ContentModule {
        ContentModule::default()
    }

    /// The appliers the composition root assembled — every kind's owner.
    #[must_use]
    pub fn with_appliers(mut self, appliers: Appliers) -> ContentModule {
        self.appliers = appliers;
        self
    }

    /// The packs to apply on a first boot, in order. A pack that stands before one that it
    /// requires goes behind it: the lists of the game follow each other, and a new pack of
    /// one may require a pack of a later one (doc 53, Q-53-25).
    #[must_use]
    pub fn with_boot_packs(mut self, packs: Vec<Pack>) -> ContentModule {
        self.boot_packs = in_load_order(packs);
        self
    }

    /// Defer this new pack while an active dependency is at an older version,
    /// or an earlier opted-in boot dependency was deferred for that same reason.
    /// Staff must upgrade that dependency explicitly; a later boot retries the
    /// seed. Missing, retired, held, newer or digest-mismatched dependencies
    /// still fail boot, as do all apply errors. Existing latches are unchanged.
    #[must_use]
    pub fn wait_for_dependency_upgrades(mut self, pack: CanonicalId) -> ContentModule {
        self.wait_for_upgrades.insert(pack);
        self
    }

    /// The packs this module applies on a first boot.
    #[must_use]
    pub fn boot_packs(&self) -> &[Pack] {
        &self.boot_packs
    }
}

impl GameModule for ContentModule {
    fn name(&self) -> &'static str {
        NS
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        reg.classify_commands(CommandCompatibility::LegacyPostImage);
        reg.state(ContentState {
            latches: Latches::new(),
            appliers: self.appliers.clone(),
        });
        Ok(())
    }

    fn on_world_loaded(
        &mut self,
        ctx: &mut ModuleCtx<'_>,
        data: ModuleBootData,
    ) -> Result<(), ModError> {
        let latches = Latches::load(&data.kv);
        for (key, reason) in latches.held() {
            tracing::error!(%key, %reason, "content: a latch document is held undecodable; its pack cannot be applied or retired until it is repaired");
        }
        {
            let slot = ctx
                .state_mut::<ContentState>()
                .ok_or_else(|| ModError::msg("content: state slot missing"))?;
            slot.latches = latches;
        }
        let mut deferred = BTreeMap::new();
        let shipped: BTreeMap<&CanonicalId, u32> = self
            .boot_packs
            .iter()
            .map(|pack| (pack.manifest().id(), pack.manifest().version()))
            .collect();
        for pack in &self.boot_packs {
            let id = pack.manifest().id().clone();
            let already = ctx
                .state::<ContentState>()
                .and_then(|s| s.latches.applied(&id).cloned());
            // A new pack goes in over a trial of a pack that it requires.
            let over_trials = match (&already, ctx.state::<ContentState>()) {
                (None, Some(s)) => {
                    let trial = |pin: &PackRequirement| {
                        (shipped.get(&pin.id) == Some(&pin.version))
                            .then(|| s.latches.newer_than(&pin.id, pin.version))
                            .flatten()
                    };
                    pack.manifest()
                        .requires()
                        .iter()
                        .any(|pin| trial(pin).is_some())
                        .then(|| pack.raised(pack.manifest().version(), trial))
                        .transpose()
                        .map_err(|error| ModError::msg(format!("content: {id}: {error}")))?
                }
                _ => None,
            };
            let pack = over_trials.as_ref().unwrap_or(pack);
            if already.is_none()
                && self.wait_for_upgrades.contains(&id)
                && ctx.state::<ContentState>().is_some_and(|s| {
                    if s.latches.is_held(&id) {
                        return false;
                    }
                    let mut older = false;
                    let compatible = pack.manifest().requires().iter().all(|r| {
                        if s.latches.is_held(&r.id) {
                            return false;
                        }
                        let Some(latch) = s.latches.applied(&r.id) else {
                            let waits = deferred.get(&r.id).is_some_and(|(version, digest)| {
                                *version == r.version
                                    && r.digest.is_none_or(|required| required == *digest)
                            });
                            older |= waits;
                            return waits;
                        };
                        if s.latches.is_held(&r.id)
                            || latch.is_retired()
                            || latch.version() > r.version
                        {
                            return false;
                        }
                        if latch.version() < r.version {
                            older = true;
                            return true;
                        }
                        r.digest.is_none_or(|digest| digest == latch.digest())
                    });
                    compatible && older
                })
            {
                deferred.insert(
                    id.clone(),
                    (pack.manifest().version(), pack.manifest().digest()),
                );
                tracing::warn!(pack = %id, requires = ?pack.manifest().requires(),
                    "content: new boot pack deferred until staff upgrade its dependencies with @atlas/pack plan and apply; restart or apply this pack afterwards");
                continue;
            }
            match already {
                None => match apply_pack(ctx, pack) {
                    Ok((applied, report)) => {
                        if let Some(reason) = report.anomaly {
                            return Err(ModError::msg(format!(
                                "content: first-boot pack {id}@{} stopped: {reason}",
                                pack.manifest().version()
                            )));
                        }
                        tracing::info!(
                            pack = %id,
                            version = applied.version(),
                            created = report.created,
                            "content: first-boot pack applied"
                        );
                    }
                    Err(error) => {
                        return Err(ModError::msg(format!(
                            "content: first-boot pack {id}@{} refused: {error}",
                            pack.manifest().version()
                        )));
                    }
                },
                Some(latch) if latch.is_retired() => {
                    tracing::info!(pack = %id, "content: shipped pack is retired; not re-applied at boot");
                }
                Some(latch) if latch.version() < pack.manifest().version() => {
                    tracing::info!(
                        pack = %id,
                        applied = latch.version(),
                        shipped = pack.manifest().version(),
                        "content: a newer version of a shipped pack is available; `@atlas/pack plan` shows the diff"
                    );
                }
                Some(latch)
                    if latch.version() == pack.manifest().version()
                        && ctx.state::<ContentState>().is_some_and(|slot| {
                            holds_another_text(&slot.latches, &latch, pack)
                        }) =>
                {
                    tracing::warn!(
                        pack = %id,
                        version = latch.version(),
                        "content: this world holds another text under the version of the shipped pack; if that is a trial that was merged since, only the spelling of its numbers may differ (docs/ops.md, content pull requests)"
                    );
                }
                Some(_) => {}
            }
        }
        Ok(())
    }
}

/// Whether `latch` was made from another text than `pack`. A pack that was applied over a trial of a
/// required pack pins the trial, and that alone is no other text.
fn holds_another_text(latches: &Latches, latch: &Applied, pack: &Pack) -> bool {
    latch.digest() != pack.manifest().digest()
        && !pack
            .raised(pack.manifest().version(), |pin| {
                latches.newer_than(&pin.id, pin.version)
            })
            .is_ok_and(|raised| raised.manifest().digest() == latch.digest())
}

/// Run every pre-mutation check against this world's latches and composed appliers
/// without writing anything (doc 34 cut CS.0a).
///
/// # Errors
///
/// [`ApplyError`] for any refusal `apply_pack` would return before mutating the world.
pub fn check_pack(ctx: &Ctx<'_>, pack: &Pack) -> Result<crate::apply::Plan, ApplyError> {
    let Some(slot) = ctx.w.module_state::<ContentState>() else {
        return Err(ApplyError::Held {
            pack: format!(
                "{} (no content state slot on this world)",
                pack.manifest().id()
            ),
        });
    };
    crate::apply::check_pack(ctx, &slot.latches, &slot.appliers, pack)
}

/// Apply `pack` against this world's latches with the composed appliers.
///
/// The apply works on a copy of the latches (it needs both the world and latches
/// mutably). The state slot retains the pre-apply snapshot so appliers can resolve
/// declared dependencies. The resulting latches replace it even after a refusal.
///
/// # Errors
///
/// [`ApplyError`] when nothing was touched; a missing state slot is reported as
/// [`ApplyError::Held`] naming the pack, since without the slot no latch can be read.
pub fn apply_pack(ctx: &mut Ctx<'_>, pack: &Pack) -> Result<(Applied, ApplyReport), ApplyError> {
    with_state(
        ctx,
        pack.manifest().id().as_str(),
        |ctx, latches, appliers| apply(ctx, latches, appliers, pack),
    )
}

/// Retire `pack` against this world's latches. See [`apply_pack`] for the borrow
/// discipline.
///
/// # Errors
///
/// [`ApplyError`] when nothing was touched.
pub fn retire_pack(
    ctx: &mut Ctx<'_>,
    pack: &mush_core::CanonicalId,
    reason: &str,
) -> Result<(Applied, ApplyReport), ApplyError> {
    with_state(ctx, pack.as_str(), |ctx, latches, appliers| {
        crate::apply::retire_pack(ctx, latches, appliers, pack, reason)
    })
}

/// Run `f` on copied latches while keeping the pre-apply snapshot readable.
///
/// WS03-S14: applying a pack is something an OWNER asks for — `@atlas/pack
/// apply` runs under the atlas's identity, `+build` under worldgen's — so the
/// checked `Ctx::state_mut` would refuse this write of the content module's own
/// slot and the latch would go to the store without ever reaching RAM. Same
/// crate, same module, only the context's name differs, so the unchecked world
/// accessor is the right spelling and `state-slot-owners.toml` wants no row
/// (that file baselines a crate writing ANOTHER module's slot).
fn with_state<T>(
    ctx: &mut Ctx<'_>,
    pack: &str,
    f: impl FnOnce(&mut Ctx<'_>, &mut Latches, &Appliers) -> Result<T, ApplyError>,
) -> Result<T, ApplyError> {
    let Some(slot) = ctx.w.module_state_mut::<ContentState>() else {
        return Err(ApplyError::Held {
            pack: format!("{pack} (no content state slot on this world)"),
        });
    };
    let mut latches = slot.latches.clone();
    let appliers = slot.appliers.clone();
    let result = f(ctx, &mut latches, &appliers);
    if let Some(slot) = ctx.w.module_state_mut::<ContentState>() {
        slot.latches = latches;
    }
    if result.is_ok() {
        // The objects are in the world now, or gone from it, also when it stopped part way and the
        // command that asked for it refuses. Without the latch the next try would make them again.
        ctx.out.pin_deferred();
    }
    result
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{ClockRef, ClockStamp};

    fn pack(id: &str, version: u32, name: &str, requires: serde_json::Value) -> Pack {
        let pack: Pack = serde_json::from_value(serde_json::json!({
            "manifest": {
                "id": id,
                "version": version,
                "kind": "neighborhood",
                "digest": "0".repeat(64),
                "requires": requires,
            },
            "entries": {"one": {"kind": "thing", "def": {"name": name}}},
        }))
        .unwrap();
        pack.raised(version, |_| None).unwrap()
    }

    fn latch(pack: &Pack) -> Applied {
        let at = ClockStamp {
            clock: ClockRef::WorldIc { generation: 1 },
            at: 0,
        };
        let manifest = pack.manifest();
        Applied::new(
            manifest.id().clone(),
            manifest.version(),
            manifest.digest(),
            at,
            BTreeMap::new(),
            false,
            None,
        )
        .unwrap()
    }

    #[test]
    fn a_shipped_text_under_the_version_of_a_trial_is_another_text() {
        let none = serde_json::json!([]);
        let shipped = pack("cast", 3, "merged", none.clone());
        let mut latches = Latches::new();
        assert!(!holds_another_text(&latches, &latch(&shipped), &shipped));
        let trial = latch(&pack("cast", 3, "trial", none.clone()));
        assert!(holds_another_text(&latches, &trial, &shipped));

        // Applied over a trial of a required pack: the pin differs, and the text does not.
        let pinned = pack(
            "cast",
            3,
            "merged",
            serde_json::json!([{"id": "base", "version": 2}]),
        );
        let over = latch(&pinned.raised(3, |_| Some(5)).unwrap());
        assert!(holds_another_text(&latches, &over, &pinned));
        latches.set(latch(&pack("base", 5, "trial", none)));
        assert!(!holds_another_text(&latches, &over, &pinned));
    }
}
