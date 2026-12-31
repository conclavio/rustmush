//! [`PartyIndex`] — the records of a table by the parties to them (doc 53c §3.2).

use std::collections::{BTreeSet, HashMap};

use mush_org::PrincipalId;

/// **The records of a table by the parties to them**, so that one party's are found without a walk
/// of everybody's. Those of a party stand with the unfinished ones first, in id order, and then
/// the finished ones, so a reader of what is live now never meets what is over.
///
/// The writer of the table keeps it: with every record it writes it [`remove`](Self::remove)s the
/// one that stood there and [`insert`](Self::insert)s the new one. It is derived. It is rebuilt with
/// the table at a boot and never stored.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PartyIndex<Id> {
    /// Each id beside whether its record is finished.
    of: HashMap<PrincipalId, BTreeSet<(bool, Id)>>,
}

impl<Id> Default for PartyIndex<Id> {
    fn default() -> Self {
        Self { of: HashMap::new() }
    }
}

impl<Id: Copy + Ord> PartyIndex<Id> {
    /// Add record `id` under each of its `parties`.
    pub fn insert<'p>(
        &mut self,
        parties: impl IntoIterator<Item = &'p PrincipalId>,
        finished: bool,
        id: Id,
    ) {
        for party in parties {
            self.of
                .entry(party.clone())
                .or_default()
                .insert((finished, id));
        }
    }

    /// Take record `id` out again, with the `parties` and the `finished` it was added under.
    pub fn remove<'p>(
        &mut self,
        parties: impl IntoIterator<Item = &'p PrincipalId>,
        finished: bool,
        id: Id,
    ) {
        for party in parties {
            if let Some(ids) = self.of.get_mut(party) {
                ids.remove(&(finished, id));
                if ids.is_empty() {
                    self.of.remove(party);
                }
            }
        }
    }

    /// The unfinished records of `party`, and with `finished` the finished ones after them.
    pub fn of<'a>(
        &'a self,
        party: &PrincipalId,
        finished: bool,
    ) -> impl Iterator<Item = Id> + use<'a, Id> {
        self.of
            .get(party)
            .into_iter()
            .flatten()
            .take_while(move |(done, _)| finished || !*done)
            .map(|(_, id)| *id)
    }
}
