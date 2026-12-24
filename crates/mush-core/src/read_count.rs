//! **How many stored records were read**, for the tests that hold a query to what its reader has
//! now (doc 53c §3.2). It counts records and not time, so the answer is the same on every machine.
//!
//! The readers of the tables that grow with the age of a world call [`note`] for each record they
//! hand out: the typed families here, the economy's snapshot, and in TacSim the order contracts, the
//! rig leases and the register of yard-built craft. The count belongs to the thread, so two tests
//! at once do not mix.

use std::cell::Cell;

thread_local! {
    static READ: Cell<u64> = const { Cell::new(0) };
}

/// One record was read.
#[inline]
pub fn note() {
    note_many(1);
}

/// So many records were read.
#[inline]
pub fn note_many(records: usize) {
    READ.with(|read| read.set(read.get().saturating_add(records as u64)));
}

/// The records read on this thread since the last call.
pub fn take() -> u64 {
    READ.take()
}
