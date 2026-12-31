//! The economy's outbound event seam (E4c, 08c §6.1 item 3 / §12.4).
//!
//! [`crate::EconomicEvent`] is the pre-C6 form of doc 09's `SemanticEvent`, and it
//! carries **ids and kinds only** (D-E4-13): no amounts, no parties, no `cause`
//! text. The reason is not squeamishness about payload size — it is that an event
//! goes to every observer at once, and observers log. A staff reason string, a
//! payer's account id or a settlement total riding an event leaks through the first
//! observer that writes it to a channel, a canon record, or a trace line. An
//! observer that needs detail asks the economy for it **under the viewer's own
//! authority**, through the disclosure filter, which is the whole point of building
//! that filter in the same cut.
//!
//! ## Post-commit, and what that buys
//!
//! Events are emitted after [`crate::api`]'s `install_commit` and after the durable
//! gate is taken — the transaction is in the journal, the projections are queued on
//! the batch, and nothing fallible remains. An observer therefore never sees a state
//! that can still be rolled back, and an observer that itself mutates the world is
//! adding to a batch that is already committing.
//!
//! ## Re-entrancy
//!
//! An observer holds `&mut Ctx` and *can* post; the canon bridge deliberately does
//! not (it commits canon and nothing else). The depth guard here is insurance for
//! the case a future observer does: the economy sweep is a tick handler, and a
//! recursive observer chain that overflowed the stack would abort the world task
//! rather than refuse one operation. Beyond [`MAX_OBSERVER_DEPTH`] the emission is
//! dropped with a loud log — events are notifications, never authority, so dropping
//! one costs a chronicle line and never money.

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::{Ctx, World};
use mush_org::PrincipalId;

use crate::contract::EconomicContract;
use crate::ids::TransactionId;
use crate::module::EconomyStore;
use crate::obligation::Obligation;
use crate::record::{
    Account, ApprovalRequest, EconomicAsset, EconomicEvent, Hold, HoldPurpose, Vault,
};

/// How deep a chain of observer-driven economy events may run before the emission
/// is dropped and logged. Four is well past every legitimate chain (a settlement
/// posts, which emits, whose observer records canon, whose observer attests a second
/// contract, which settles) and far short of anything that could exhaust a stack.
pub const MAX_OBSERVER_DEPTH: u32 = 4;

/// Something that wants to hear what the economy did.
///
/// Frozen at wiring ([`crate::EconomyModule::with_observers`]) like every other
/// table in this crate: an observer set that could change at runtime would make
/// "who saw this settlement" a function of when it happened.
pub trait EconomyObserver: Send + Sync + std::fmt::Debug {
    /// Handle one event. **Never panics** (the sweep drives the same emissions from
    /// a tick handler) and never assumes the event is the whole story.
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, ev: &EconomicEvent);

    /// Hear of **every write of a record**, also of one that an event is too much for: a charge
    /// that is taken once more, an acceptance, a balance. It is for whoever tells a reader that
    /// what they see has changed. It gets no `Ctx`, so nothing can be posted from it.
    fn on_written(&self, w: &mut World, record: Written<'_>) {
        let _ = (w, record);
    }
}

/// One record of the economy as it was just written.
#[derive(Clone, Copy, Debug)]
pub enum Written<'a> {
    /// An account: its balance, what is held on it, its status or its rule.
    Account(&'a Account),
    /// A hold.
    Hold(&'a Hold),
    /// A debt.
    Obligation {
        /// The debt as it is now.
        debt: &'a Obligation,
        /// Its two sides before.
        before: &'a [PrincipalId],
    },
    /// A contract.
    Contract {
        /// The contract as it is now.
        contract: &'a EconomicContract,
        /// Its parties before.
        before: &'a [PrincipalId],
    },
    /// A request for an approval.
    Approval(&'a ApprovalRequest),
    /// An asset: its title, its assignment, a claim on it, a theft report, whether it is frozen. A
    /// reader is told only when what they may read of it changed, so it comes with how it was.
    Asset {
        /// The asset as it is now.
        asset: &'a EconomicAsset,
        /// As it was before, `None` for a new one.
        before: Option<&'a EconomicAsset>,
    },
    /// A vault: that it was made, its status, its owner or its name, or the things that lie in it. The
    /// goods in it are the inventory's to tell of.
    Vault {
        /// The vault as it is now.
        vault: &'a Vault,
        /// As it was before it changed hands.
        before: Option<&'a Vault>,
    },
}

/// Tell every wired observer of one write.
pub(crate) fn written(w: &mut World, record: Written<'_>) {
    let observers = w
        .module_state::<EconomyStore>()
        .map(EconomyStore::observers);
    for observer in observers.iter().flat_map(|table| table.iter()) {
        observer.on_written(w, record);
    }
}

/// Tell of each asset that a post changed and nobody was told of yet.
pub(crate) fn tell_assets(w: &mut World) {
    let store = w.module_state_mut::<EconomyStore>();
    let changed = store.map(|store| store.snapshot.take_untold_assets());
    for (object, before) in changed.unwrap_or_default() {
        let store = w.module_state::<EconomyStore>();
        let asset = store.and_then(|store| store.snapshot().asset(object).cloned());
        if let Some(asset) = &asset {
            let before = before.as_ref();
            written(w, Written::Asset { asset, before });
        }
    }
}

/// Tell of the records of every transaction that nobody was told of yet: those of a closed action
/// (a purchase of a mind's license, a core fitted), whose commit installs its money itself. A
/// contract is told of when the transaction moves its escrow, and a hold that went with its ship by the
/// install itself, which leaves word of it (`EconomyStore::untold_vaults`).
pub(crate) fn tell_posts(w: &mut World) {
    let Some(store) = w.module_state_mut::<EconomyStore>() else {
        return;
    };
    let from = std::mem::replace(&mut store.next_untold, store.next_transaction);
    if from == store.next_transaction {
        return;
    }
    let sold = std::mem::take(&mut store.untold_vaults);
    let mut accounts = BTreeSet::new();
    let mut holds = BTreeSet::new();
    let mut contracts = BTreeSet::new();
    let mut approvals = BTreeSet::new();
    for (_, post) in store.transactions.range(TransactionId(from)..) {
        accounts.extend(post.lines.iter().map(|line| line.account));
        for effect in &post.hold_effects {
            accounts.insert(effect.hold.account);
            holds.insert(effect.hold.id);
            if let HoldPurpose::Escrow { contract } = effect.hold.purpose {
                contracts.insert(contract);
            }
        }
        approvals.extend(post.consumed_approval);
    }
    let now = store.snapshot();
    let accounts: Vec<_> = accounts
        .iter()
        .filter_map(|id| now.account(*id))
        .cloned()
        .collect();
    let holds: Vec<_> = holds
        .iter()
        .filter_map(|id| now.hold(*id))
        .cloned()
        .collect();
    let contracts: Vec<_> = contracts
        .iter()
        .filter_map(|id| now.contract(*id))
        .cloned()
        .collect();
    let approvals: Vec<_> = approvals
        .iter()
        .filter_map(|id| now.approval(*id))
        .cloned()
        .collect();
    let sold: Vec<_> = sold
        .into_iter()
        .filter_map(|before| Some((now.vault(before.id)?.clone(), before)))
        .collect();
    let contracts = contracts.iter().map(|contract| Written::Contract {
        contract,
        before: &[],
    });
    let sold = sold.iter().map(|(vault, before)| Written::Vault {
        vault,
        before: Some(before),
    });
    let records = accounts.iter().map(Written::Account);
    let records = records.chain(holds.iter().map(Written::Hold));
    let records = records.chain(approvals.iter().map(Written::Approval));
    for record in records.chain(contracts).chain(sold) {
        written(w, record);
    }
    tell_assets(w);
}

/// The wiring-frozen observer table.
pub type ObserverTable = Arc<Vec<Arc<dyn EconomyObserver>>>;

/// Restores the depth counter **however** the emission ends (E4c verify fold, V6).
///
/// An observer is trusted composition-root code, but a panic in one used to leave
/// `event_depth` incremented forever: `catch_unwind` at the world-task boundary meant
/// the world survived, the counter did not come back down, and after four such
/// panics every economic event in the process was silently dropped — the chronicle
/// stopped, and nothing said why. A drop guard is the only shape that cannot be
/// skipped.
struct DepthGuard;

impl Drop for DepthGuard {
    fn drop(&mut self) {
        DEPTH.with(|d| d.set(d.get().saturating_sub(1)));
    }
}

thread_local! {
    /// The live emission depth. It is thread-local rather than a store field for the
    /// drop guard's sake: `Drop::drop` gets no `&mut Ctx`, and a guard that needed
    /// one could not run on the unwind path — which is the whole point of it.
    static DEPTH: std::cell::Cell<u32> = const { std::cell::Cell::new(0) };
}

/// The live emission depth (for the store's diagnostic view and the tests).
#[must_use]
pub fn observer_depth() -> u32 {
    DEPTH.with(std::cell::Cell::get)
}

/// Deliver one event to every wired observer, post-commit.
pub(crate) fn emit(ctx: &mut Ctx<'_>, ev: &EconomicEvent) {
    let observers = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        if store.observers.is_empty() {
            return;
        }
        store.observers()
    };
    let depth = DEPTH.with(std::cell::Cell::get);
    if depth >= MAX_OBSERVER_DEPTH {
        tracing::error!(
            depth,
            event = ?ev,
            "economy: observer chain hit its depth cap; the event was dropped"
        );
        // **And page.** A dropped event costs a chronicle line — a public settlement
        // that never becomes canon, a delinquency nobody is told about — and a cap hit
        // silently in a log is a cap nobody knows was hit. Level 2, deduped on the
        // subject, so a runaway chain opens one record and not a thousand.
        page_dropped(ctx, ev);
        return;
    }
    DEPTH.with(|d| d.set(depth.saturating_add(1)));
    let _guard = DepthGuard;
    // Kept in step for `@econ/audit`'s diagnostic view; the guard above is what makes
    // the counter honest.
    if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
        store.event_depth = depth.saturating_add(1);
    }
    for o in observers.iter() {
        o.on_economic_event(ctx, ev);
    }
    if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
        store.event_depth = depth;
    }
}

/// Open (or reuse) the level-2 record for an emission the depth cap dropped.
///
/// The subject is **the contract whose emission was dropped** when the event names
/// one, so a staffer is pointed at the settlement that lost its chronicle line rather
/// than at "the economy".
fn page_dropped(ctx: &mut Ctx<'_>, ev: &EconomicEvent) {
    let (subject, what) = match ev {
        EconomicEvent::ContractChanged { id, state, .. } => (
            crate::escalation::EscalationSubject::Contract(*id),
            format!("contract #{id}'s transition to {state:?}"),
        ),
        EconomicEvent::ObligationChanged { id, status_kind } => (
            crate::escalation::EscalationSubject::Obligation(*id),
            format!("obligation #{id}'s transition to {status_kind:?}"),
        ),
        // R8: a dropped announcement has its own subject. It shared `Economy` with the
        // level-3 freeze record, and `open_freeze_record` opens nothing while any
        // `Economy` record stands — so a dropped chronicle line could suppress the
        // record that says the whole economy is frozen.
        EconomicEvent::TransactionPosted { .. }
        | EconomicEvent::HoldChanged { .. }
        | EconomicEvent::AssetTitleChanged { .. } => (
            crate::escalation::EscalationSubject::DroppedPage,
            "an economic event".to_string(),
        ),
        // A dropped page is about the record that could not be announced; paging
        // the same subject again is what the ladder's dedupe is for.
        EconomicEvent::EscalationOpened { id, .. } => (
            crate::escalation::EscalationSubject::DroppedPage,
            format!("escalation #{id}'s staff page"),
        ),
    };
    let now = ctx.w.now();
    let _ = crate::sweep::page(
        ctx,
        crate::escalation::EscalationKind::AnnouncementDropped,
        subject,
        None,
        format!(
            "the economy's observer chain hit its depth cap ({MAX_OBSERVER_DEPTH}) and {what} was \
             never announced; the money moved and its chronicle line did not"
        ),
        vec!["@econ/alerts".to_string()],
        now,
    );
}
