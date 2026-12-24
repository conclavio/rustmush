//! [`WorksTable`](crate::port::works_table::WorksTable) — the works and yard order contracts, with who each is for (doc 53c §3.2).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::read_count;
use mush_economy::PartyIndex;
use mush_org::PrincipalId;

use crate::port::works::{DarkContract, WorksContract, WorksState};

/// **The order contracts by number.** A closed one is kept for good, so the table grows with the
/// age of the world. [`insert`](Self::insert) is its one writer and keeps the indexes beside it;
/// they are derived, so a boot builds them as it reads the documents.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct WorksTable {
    rows: BTreeMap<u64, WorksState>,
    /// By the one who booked it and the one it is for, the closed ones last.
    by_party: PartyIndex<u64>,
    /// Those not closed.
    open: BTreeSet<u64>,
    /// Those whose document does not read.
    dark: BTreeSet<u64>,
}

/// The one who booked `c`, and the one it is for.
fn parties(c: &WorksContract) -> [PrincipalId; 2] {
    [PrincipalId::Object(c.requester), c.beneficiary.clone()]
}

impl WorksTable {
    /// Write order `id`.
    pub(crate) fn insert(&mut self, id: u64, state: WorksState) {
        if let Some(WorksState::Present(old)) = self.rows.get(&id) {
            self.by_party
                .remove(&parties(old), old.closed.is_some(), id);
        }
        self.open.remove(&id);
        self.dark.remove(&id);
        match &state {
            WorksState::Present(c) => {
                self.by_party.insert(&parties(c), c.closed.is_some(), id);
                if c.closed.is_none() {
                    self.open.insert(id);
                }
            }
            WorksState::Unreadable(_) => {
                self.dark.insert(id);
            }
        }
        self.rows.insert(id, state);
    }

    /// Order `id`, as it stands.
    pub(crate) fn get(&self, id: u64) -> Option<&WorksState> {
        self.rows.get(&id).inspect(|_| read_count::note())
    }

    fn present(&self, id: u64) -> Option<&WorksContract> {
        match self.get(id)? {
            WorksState::Present(c) => Some(c),
            WorksState::Unreadable(_) => None,
        }
    }

    /// Every order there ever was that reads, by number.
    pub(crate) fn all(&self) -> impl Iterator<Item = &WorksContract> {
        self.rows.keys().filter_map(|id| self.present(*id))
    }

    /// The open orders, by number.
    pub(crate) fn open(&self) -> impl Iterator<Item = &WorksContract> {
        self.open.iter().filter_map(|id| self.present(*id))
    }

    /// The open orders that `party` booked or that are for them, by number, and with `closed` the
    /// closed ones after them.
    pub(crate) fn of<'a>(
        &'a self,
        party: &PrincipalId,
        closed: bool,
    ) -> impl Iterator<Item = &'a WorksContract> + use<'a> {
        self.by_party
            .of(party, closed)
            .filter_map(|id| self.present(id))
    }

    /// The orders whose document does not read, by number, with what each still names.
    pub(crate) fn dark(&self) -> impl Iterator<Item = (u64, &DarkContract)> {
        self.dark.iter().filter_map(|id| match self.get(*id)? {
            WorksState::Present(_) => None,
            WorksState::Unreadable(dark) => Some((*id, dark)),
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::works::Close;
    use mush_core::ObjId;
    use serde_json::json;

    fn order(
        id: u64,
        requester: u32,
        beneficiary: PrincipalId,
        closed: Option<Close>,
    ) -> WorksState {
        let order = json!({
            "id": id, "front": "works", "facility": 1, "escrow_crate": 1, "requester": requester,
            "payer": beneficiary, "beneficiary": beneficiary, "account": 1, "house": false,
            "pack": "tacsim.recipes", "version": 1, "recipe": "fittings", "quantity": 1,
            "bill": [{ "good": "metals", "units": 1 }], "work_units": 24, "booked_ic": 0,
            "booking_minor": 0, "order": null, "unbound": 0, "delivered_ic": null,
            "storage_days": 0, "acts": 0, "owed": null, "closed": closed,
        });
        WorksState::Present(Box::new(serde_json::from_value(order).expect("an order")))
    }

    /// What each index gives is what a walk of every order finds, and what a boot would build.
    fn check(table: &WorksTable, when: &str) {
        let ids = |orders: &mut dyn Iterator<Item = &WorksContract>| -> Vec<u64> {
            orders.map(|c| c.id).collect()
        };
        let walk =
            |keep: &dyn Fn(&WorksContract) -> bool| ids(&mut table.all().filter(|c| keep(c)));
        let open = |c: &WorksContract| c.closed.is_none();
        assert_eq!(ids(&mut table.open()), walk(&open), "{when}: open");
        for who in 1..=4 {
            for party in [
                PrincipalId::Object(ObjId(who)),
                PrincipalId::Organization(mush_org::OrgId(who.into())),
            ] {
                let theirs = |c: &WorksContract| parties(c).contains(&party);
                let live = walk(&|c| open(c) && theirs(c));
                let over = walk(&|c| !open(c) && theirs(c));
                assert_eq!(ids(&mut table.of(&party, false)), live, "{when}: {party:?}");
                let all = [live, over].concat();
                assert_eq!(ids(&mut table.of(&party, true)), all, "{when}: {party:?}");
            }
        }
        let mut again = WorksTable::default();
        for (id, state) in &table.rows {
            again.insert(*id, state.clone());
        }
        assert_eq!(&again, table, "{when}: after a restart");
    }

    #[test]
    fn the_orders_of_a_party_are_those_a_walk_finds_after_any_write() {
        let own = |who: u32| PrincipalId::Object(ObjId(who));
        let guild = PrincipalId::Organization(mush_org::OrgId(3));
        let mut table = WorksTable::default();
        for (when, id, state) in [
            ("one's own", 7, order(7, 1, own(1), None)),
            ("for a guild", 5, order(5, 1, guild.clone(), None)),
            ("another's", 6, order(6, 2, own(2), None)),
            ("for somebody else now", 7, order(7, 1, own(2), None)),
            ("closed", 5, order(5, 1, guild, Some(Close::Collected))),
            ("closed too", 7, order(7, 1, own(2), Some(Close::Seized))),
            (
                "unreadable",
                6,
                WorksState::Unreadable(DarkContract::default()),
            ),
            ("repaired", 6, order(6, 2, own(4), None)),
            (
                "never read",
                8,
                WorksState::Unreadable(DarkContract::default()),
            ),
        ] {
            table.insert(id, state);
            check(&table, when);
        }
        assert_eq!(table.dark().map(|(id, _)| id).collect::<Vec<_>>(), [8]);
    }
}
