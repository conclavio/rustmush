//! [`LeaseTable`] — the rig leases, with the rig each one is on (doc 53c §3.2).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{ObjId, read_count};

use crate::port::tv::{TvLease, TvLeaseState};

/// **The rig leases by number.** A returned one is kept for good, so the table grows with the age
/// of the world. [`insert`](Self::insert) is its one writer and keeps the indexes beside it; they
/// are derived, so a boot builds them as it reads the documents.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct LeaseTable {
    rows: BTreeMap<u64, TvLeaseState>,
    /// Those not returned.
    live: BTreeSet<u64>,
    /// Those that read, by rig. A rig's returned ones stand apart from the others.
    by_rig: BTreeSet<(ObjId, bool, u64)>,
}

impl LeaseTable {
    /// Write lease `id`.
    pub(crate) fn insert(&mut self, id: u64, state: TvLeaseState) {
        if let Some(TvLeaseState::Present(old)) = self.rows.get(&id) {
            self.live.remove(&id);
            self.by_rig.remove(&(old.tv, !old.live(), id));
        }
        if let TvLeaseState::Present(lease) = &state {
            if lease.live() {
                self.live.insert(id);
            }
            self.by_rig.insert((lease.tv, !lease.live(), id));
        }
        self.rows.insert(id, state);
    }

    /// Lease `id`, as it stands.
    pub(crate) fn get(&self, id: u64) -> Option<&TvLeaseState> {
        self.rows.get(&id).inspect(|_| read_count::note())
    }

    fn present(&self, id: u64) -> Option<&TvLease> {
        match self.get(id)? {
            TvLeaseState::Present(lease) => Some(lease),
            TvLeaseState::Unreadable { .. } => None,
        }
    }

    /// Every lease there ever was, by number.
    pub(crate) fn values(&self) -> impl Iterator<Item = &TvLeaseState> {
        self.rows.values().inspect(|_| read_count::note())
    }

    /// The leases not returned, by number.
    pub(crate) fn live(&self) -> impl Iterator<Item = &TvLease> {
        self.live.iter().filter_map(|id| self.present(*id))
    }

    fn on(&self, rig: ObjId, returned: bool) -> impl DoubleEndedIterator<Item = u64> + '_ {
        self.by_rig
            .range((rig, returned, 0)..=(rig, returned, u64::MAX))
            .map(|(.., id)| *id)
    }

    /// The first lease on `rig` that is not returned.
    pub(crate) fn live_on(&self, rig: ObjId) -> Option<&TvLease> {
        self.present(self.on(rig, false).next()?)
    }

    /// The last lease there was on `rig`, returned or not.
    pub(crate) fn last_on(&self, rig: ObjId) -> Option<&TvLease> {
        let last = |returned| self.on(rig, returned).next_back();
        self.present(last(false).max(last(true))?)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::tv::TvLeaseStatus::{self, Active, Forfeit, Returned};

    fn lease(id: u64, rig: u32, status: TvLeaseStatus) -> TvLeaseState {
        let house = TvLease::house_view(ObjId(rig), "OWP-TV-01", ObjId(7), ObjId(8), 1);
        TvLeaseState::Present(TvLease {
            lease: id,
            status,
            ..house
        })
    }

    /// What each index gives is what a walk of every lease finds, and what a boot would build.
    fn check(table: &LeaseTable, when: &str) {
        let walk = |keep: &dyn Fn(&TvLease) -> bool| -> Vec<u64> {
            let read = table.values().filter_map(|state| match state {
                TvLeaseState::Present(lease) => Some(lease),
                TvLeaseState::Unreadable { .. } => None,
            });
            read.filter(|lease| keep(lease))
                .map(|lease| lease.lease)
                .collect()
        };
        let live: Vec<u64> = table.live().map(|lease| lease.lease).collect();
        assert_eq!(live, walk(&TvLease::live), "{when}: live");
        for rig in (1..=3).map(ObjId) {
            let on = walk(&|lease| lease.tv == rig);
            let live = walk(&|lease| lease.tv == rig && lease.live());
            let id = |lease: Option<&TvLease>| lease.map(|lease| lease.lease);
            assert_eq!(id(table.live_on(rig)), live.first().copied(), "{when}");
            assert_eq!(id(table.last_on(rig)), on.last().copied(), "{when}");
        }
        let mut again = LeaseTable::default();
        for (id, state) in &table.rows {
            again.insert(*id, state.clone());
        }
        assert_eq!(&again, table, "{when}: after a restart");
    }

    #[test]
    fn the_leases_of_a_rig_are_those_a_walk_finds_after_any_write() {
        let dark = TvLeaseState::Unreadable {
            pilot: None,
            hull: None,
            tv: Some(ObjId(1)),
        };
        let mut table = LeaseTable::default();
        for (when, id, state) in [
            ("leased", 5, lease(5, 1, Active)),
            ("another rig", 6, lease(6, 2, Active)),
            ("returned", 5, lease(5, 1, Returned)),
            ("leased again", 9, lease(9, 1, Active)),
            ("run out", 9, lease(9, 1, Forfeit)),
            ("an older one that is late", 7, lease(7, 1, Returned)),
            ("another rig now", 6, lease(6, 3, Active)),
            ("unreadable", 9, dark.clone()),
            ("repaired", 9, lease(9, 1, Returned)),
            ("never read", 10, dark),
        ] {
            table.insert(id, state);
            check(&table, when);
        }
        assert_eq!(table.last_on(ObjId(1)).map(|lease| lease.lease), Some(9));
    }

    /// However often a rig was leased before, whoever asks about it now reads one lease.
    #[test]
    fn a_rig_is_read_without_its_past_leases() {
        let mut table = LeaseTable::default();
        for id in 1..=500 {
            table.insert(id, lease(id, 1, Returned));
        }
        table.insert(501, lease(501, 1, Active));
        let _ = read_count::take();
        assert!(table.live_on(ObjId(1)).is_some() && table.last_on(ObjId(1)).is_some());
        assert_eq!((table.live().count(), read_count::take()), (1, 3));
    }
}
