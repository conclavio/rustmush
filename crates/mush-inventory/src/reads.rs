//! What a check reads, for a check that a command and a panel both ask.

use mush_core::action_state::{ModuleActionStateReadError, StateFamilyPage};
use mush_core::{Ctx, HookReadContext, StateFamilyHandle, World};

/// **The read half of a [`Ctx`]**, which the [`HookReadContext`] of a panel's query has too (doc 53c §3,
/// rule 2): a check that takes this is the command's own, and the panel can ask it.
pub trait Reads {
    /// The world.
    fn world(&self) -> &World;
    /// One record of `family`, `None` when there is none.
    ///
    /// # Errors
    ///
    /// The record does not read, or this module may not read it.
    fn record<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        key: &K,
    ) -> Result<Option<&V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static;
    /// One page of `family`, from after `after`.
    ///
    /// # Errors
    ///
    /// As [`Self::record`]'s.
    fn page<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        after: Option<&str>,
        limit: usize,
    ) -> Result<StateFamilyPage<'_, V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static;
}

impl Reads for Ctx<'_> {
    fn world(&self) -> &World {
        self.w
    }

    fn record<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        key: &K,
    ) -> Result<Option<&V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        self.action_state(family, key)
    }

    fn page<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        after: Option<&str>,
        limit: usize,
    ) -> Result<StateFamilyPage<'_, V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        self.scan_action_state(family, after, limit)
    }
}

impl Reads for HookReadContext<'_> {
    fn world(&self) -> &World {
        HookReadContext::world(self)
    }

    fn record<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        key: &K,
    ) -> Result<Option<&V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        self.action_state(family, key)
    }

    fn page<K, V>(
        &self,
        family: &StateFamilyHandle<K, V>,
        after: Option<&str>,
        limit: usize,
    ) -> Result<StateFamilyPage<'_, V>, ModuleActionStateReadError>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        self.scan_action_state(family, after, limit)
    }
}
