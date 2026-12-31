//! [`LeaseTable`](crate::port::lease_table::LeaseTable) — the rig leases, with the rig each one is on and the pilot who took it (doc 53c
//! §3.2).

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
    /// Those that read, by pilot. Theirs that are not over stand first, then the returned ones of a
    /// rig that was written off, which bar another lease for a while, and then the rest.
    by_pilot: BTreeSet<(ObjId, Over, u64)>,
    /// Those whose document does not read.
    dark: BTreeSet<u64>,
}

/// How far a lease is over.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
enum Over {
    Live,
    WrittenOff,
    Returned,
}

fn over(lease: &TvLease) -> Over {
    match (lease.live(), lease.written_off) {
        (true, _) => Over::Live,
        (false, true) => Over::WrittenOff,
        (false, false) => Over::Returned,
    }
}

impl LeaseTable {
    /// Write lease `id`.
    pub(crate) fn insert(&mut self, id: u64, state: TvLeaseState) {
        if let Some(TvLeaseState::Present(old)) = self.rows.get(&id) {
            self.live.remove(&id);
            self.by_rig.remove(&(old.tv, !old.live(), id));
            self.by_pilot.remove(&(old.pilot, over(old), id));
        }
        self.dark.remove(&id);
        if let TvLeaseState::Present(lease) = &state {
            if lease.live() {
                self.live.insert(id);
            }
            self.by_rig.insert((lease.tv, !lease.live(), id));
            self.by_pilot.insert((lease.pilot, over(lease), id));
        } else {
            self.dark.insert(id);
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

    /// The leases whose document does not read, by number.
    pub(crate) fn dark(&self) -> impl Iterator<Item = &TvLeaseState> {
        self.dark.iter().filter_map(|id| self.get(*id))
    }

    /// The leases that `pilot` took, by number, those included that are over as far as `most`.
    fn taken_by(&self, pilot: ObjId, most: Over) -> impl Iterator<Item = &TvLease> {
        let of_theirs = (pilot, Over::Live, 0)..=(pilot, most, u64::MAX);
        let mut ids: Vec<u64> = self.by_pilot.range(of_theirs).map(|(.., id)| *id).collect();
        ids.sort_unstable();
        ids.into_iter().filter_map(|id| self.present(id))
    }

    /// Every lease that `pilot` ever took, by number.
    pub(crate) fn all_of(&self, pilot: ObjId) -> impl Iterator<Item = &TvLease> {
        self.taken_by(pilot, Over::Returned)
    }

    /// The leases of `pilot` that are not returned, by number.
    pub(crate) fn live_of(&self, pilot: ObjId) -> impl Iterator<Item = &TvLease> {
        self.taken_by(pilot, Over::Live)
    }

    /// The leases of `pilot` that are not returned and those of a rig that was written off, by number.
    pub(crate) fn live_or_written_off_of(&self, pilot: ObjId) -> impl Iterator<Item = &TvLease> {
        self.taken_by(pilot, Over::WrittenOff)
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
        let ids = |leases: &mut dyn Iterator<Item = &TvLease>| -> Vec<u64> {
            leases.map(|lease| lease.lease).collect()
        };
        for pilot in [7, 8].map(ObjId) {
            let theirs = |lease: &TvLease| lease.pilot == pilot;
            let kept = |lease: &TvLease| theirs(lease) && (lease.live() || lease.written_off);
            assert_eq!(ids(&mut table.all_of(pilot)), walk(&theirs), "{when}");
            let live = walk(&|lease| theirs(lease) && lease.live());
            assert_eq!(ids(&mut table.live_of(pilot)), live, "{when}");
            let found = ids(&mut table.live_or_written_off_of(pilot));
            assert_eq!(found, walk(&kept), "{when}");
        }
        let unread = |state: &&TvLeaseState| matches!(state, TvLeaseState::Unreadable { .. });
        let dark: Vec<&TvLeaseState> = table.dark().collect();
        let walked: Vec<&TvLeaseState> = table.values().filter(unread).collect();
        assert_eq!(dark, walked, "{when}: unreadable");
        let mut again = LeaseTable::default();
        for (id, state) in &table.rows {
            again.insert(*id, state.clone());
        }
        assert_eq!(&again, table, "{when}: after a restart");
    }

    /// `state`, taken by another pilot, and written off when `written_off`.
    fn of_another(state: TvLeaseState, written_off: bool) -> TvLeaseState {
        match state {
            TvLeaseState::Present(lease) => TvLeaseState::Present(TvLease {
                pilot: ObjId(8),
                written_off,
                ..lease
            }),
            dark @ TvLeaseState::Unreadable { .. } => dark,
        }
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
            ("another pilot's", 4, of_another(lease(4, 2, Active), false)),
            ("written off", 4, of_another(lease(4, 2, Returned), true)),
            (
                "a later one of theirs",
                11,
                of_another(lease(11, 2, Active), false),
            ),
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
        let pilot = ObjId(7);
        assert_eq!((table.live_of(pilot).count(), read_count::take()), (1, 1));
        assert_eq!(
            (table.all_of(pilot).count(), read_count::take()),
            (501, 501)
        );
    }
}
