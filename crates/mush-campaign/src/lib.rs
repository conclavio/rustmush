//! # mush-campaign (E7 cut 9)
//!
//! **Declared operations, formations, the funded bond and idempotent terminal
//! resolution** (10b §3.9; doc 10 §13 T6, §19 T8, §12 item 7A).
//!
//! ## The two binding constraints
//!
//! **A campaign is FUNDED, never infinite, and this crate owns no mint path.** The
//! bond is an E4 money `Hold` on the attacker's own account, placed from the
//! **command** through `mush_economy::post` (a `prepare_authoritative` provider has
//! no world and cannot place one — cut 4's As-built deviation (a)). The
//! never-negative gate is the engine's own `EconomyError::InsufficientAvailable`;
//! this crate writes no `Amount` arithmetic, no `create_system_obligation`, no
//! credit line and no faucet. Funds exhausted ⇒ the operation **pauses at its next
//! phase boundary and pages** (level 2, command filled in, subject-only stop).
//!
//! **Every reaction to durable state is a `Coarse` pull-tick.** A
//! `schedule_source`-fired action has no `&World`, `Ctx` or `Outbox` and cannot emit
//! a `WorldEvent`, and there is no world-side seam on a scheduled authoritative
//! commit (the kernel fact cut 6 established). So [`tick`] is a
//! `reg.tick(.., TickCadence::Coarse(..), ..)` on `crates/mush-housing/src/tick.rs`'s
//! exact shape — **never** an observer on a family change, **never** a
//! `schedule_source`, **never** a `WorldEvent` subscription.
//!
//! ## What it registers, and what it deliberately does not
//!
//! One `reg.state`, one `reg.tick`, three commands in three classified groups, and
//! **exactly one `FactProvider` namespace** — `campaign.*`, D-E7-30's fifth and last
//! crate. It registers **no** `schedule_source`, no `clock_provider` or
//! `domain_clock_provider`, no `state_family`, no `AuthorityGuardKind` validator, no
//! `revision_validator`, no `WorldEvent` variant and no second fact provider, and it
//! performs **no `Ctx`-level authoritative submit**: it writes exempt workflow
//! documents and posts to the economy from the command.
//!
//! It builds no second clock or pulse (cut 8's), no placement or journey mechanism
//! (cut 6's), no station control (cut 5's), no contact family (cut 7's) and no
//! minting path (cut 11's). Its edge set is `{mush-core, mush-economy, mush-canon,
//! mush-org, mush-sim}` and the wire types of its panel feed, and there is deliberately **no `mush-faction` edge**: the front
//! consequence is discharged by the ONE root canon record, which `mush-faction`'s
//! own `on_canon_recorded` observer already turns into a `Clock::advance` and an
//! `on_complete_control` flip.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

pub mod bond;
mod captain;
pub mod commands;
pub mod declare;
pub mod facts;
pub mod formation;
pub mod ids;
pub mod notice;
mod panel;
pub mod probe;
pub mod record;
pub mod recovery;
pub mod recoverycmd;
pub mod render;
pub mod seat;
pub mod seatcmd;
pub mod seatstate;
pub mod settle;
pub mod store;
pub mod terms;
pub mod tick;

#[cfg(test)]
mod testfix;

use std::sync::Arc;

use mush_core::module::{GameModule, ModError, ModuleBootData, ModuleCtx, Registrar, TickCadence};

pub use captain::CaptainFn;
pub use commands::{CAPABILITIES, OUTCOME_VOCABULARY};
pub use declare::{BondTerms, Declaration, DeclareError, declare_and_activate};
pub use facts::CampaignFactProvider;
pub use formation::{
    CategoryId, Composition, FormationAuthority, FormationError, FormationKind, FormationNode,
    MAX_ALLOWED_CATEGORIES, MAX_COMMAND_ROLES, MAX_FORMATION_DEPTH, MAX_FORMATION_MEMBERS,
    MAX_FORMATIONS_PER_OPERATION, Qualification, RoleSpec, Strictness,
};
pub use ids::{FormationId, OperationId, formation_key, operation_key};
pub use notice::{
    DEFENDER_NOTICE, DEFENDER_SUBJECT, DefenderLetter, DefenderNotice, DefenderNoticeFn,
    MAX_NOTICE_RECIPIENTS,
};
pub use panel::CAMPAIGN_FEED;
pub use probe::{CloseProbe, CloseProbes};
pub use record::{
    AudienceSpec, Bond, Consequence, ConsumerId, Favors, MAX_CONSUMER_ATTEMPTS, MAX_LABEL_BYTES,
    MAX_LEGAL_TARGETS, MAX_OBJECTIVE_BYTES, MAX_OPERATION_PARTICIPANTS, MAX_OUTCOME_NAME_BYTES,
    MAX_SIDES, MAX_STAKES, OPERATION_NOTICE_MAX, OPERATION_NOTICE_MIN, ObjectiveKind,
    ObjectiveSpec, OperationDoc, OperationRuntime, OperationState, OperationTerms, Participation,
    PauseReason, RootFact, RuntimeError, SideSpec, TaskForce, TermsError, UnitRef,
};
pub use recovery::{
    ApplicationState, MAX_RECOVERY_APPLICATIONS_PER_PRINCIPAL, MAX_RECOVERY_LOSS_VISIT,
    MAX_RECOVERY_PER_FIRE, MAX_RECOVERY_QUEUE, MAX_RETAINED_RECOVERY_RECORDS,
    RECOVERY_ACCEPT_TTL_SECS, RECOVERY_COOLDOWN_SECS, RECOVERY_QUEUE_KEY, RecoveryApplication,
    RecoveryConfig, RecoveryGrant, RecoveryPolicy, RecoveryQueue, RecoveryRecordError,
    RecoveryRefusal, accessible_operational_assets, cooldown_until, eligible,
    is_accessible_operational, live_lease_on, live_recovery_lease, loss_is_covered, next_loaner,
    recovery_application_key, recovery_grant_key,
};
pub use recoverycmd::{GrantOutcome, NO_SUCH_APPLICANT, NOT_ENABLED, grant_key};
pub use render::{
    Lens, NO_SUCH_FORMATION, NO_SUCH_OPERATION, Verbosity, lens_for, member_of, visible_operation,
};
pub use seat::{
    CrewComplement, DriverToken, EligibilitySpec, FallbackSpec, GrantState, MAX_CREW_NAMED,
    MAX_MUSTER_SLOTS, MAX_RETAINED_MUSTERS, MAX_SEAT_CHANNELS, MAX_SEAT_GRANTS_PER_OPERATION,
    MAX_SEAT_LABEL_BYTES, MAX_SEAT_OFFERS_PER_OPERATION, MusterReport, MusterSlot, RevocationTerms,
    SEAT_OFFER_TTL_SECS, SeatGrant, SeatOffer, SeatOfferId, SeatRecordError, SeatScope, SlotFill,
    crew_key, muster_key, seat_consent_hash, seat_grant_key, seat_offer_key,
};
pub use seatcmd::{NO_SUCH_CREW, NO_SUCH_SEAT};
pub use seatstate::SeatAuditHolder;
pub use settle::{
    KIND_OPERATION_ABANDONED, KIND_OPERATION_FAILED, KIND_OPERATION_RESOLVED, abandon, advance_one,
    canon_source, enter_resolving, outcome_abandons, outcome_forfeits, scope_for,
};
pub use store::{
    CampaignStore, DECLARATION_WINDOW_SECS, HeldDoc, MAX_DECLARATIONS_PER_ISSUER_WINDOW,
    MAX_FORMATION_NODES, MAX_HELD_DOCUMENTS, MAX_NOTICES_PER_ISSUER_WINDOW, MAX_OPERATIONS,
    MAX_OPERATIONS_PER_ISSUER, MAX_RETAINED_TERMINAL_OPERATIONS, META_KEY,
    NOTICE_RECIPIENT_COOLDOWN_SECS, NOTICE_WINDOW_SECS, NS, TickStats,
};
pub use terms::operation_consent_hash;
pub use tick::{
    MAX_SEATS_PER_FIRE, MAX_VISITED_PER_FIRE, MAX_WORKED_PER_FIRE, TICK_PERIOD_SECS, TICK_TAG,
    close_outcome,
};

/// The campaign module. Hand one to the composition root.
#[derive(Default)]
pub struct CampaignModule {
    formation_kinds: Option<Arc<dyn FormationAuthority>>,
    /// E7c10 B3 (10b §3.10 OPEN 4): the server-side, audit-only seat
    /// attribution log. `None` leaves it unwired and every consumer fails
    /// closed — a seat cannot be taken un-attributed, and a grant with no row
    /// refuses activation until the seat is accepted again.
    seat_audit: Option<Arc<dyn mush_core::SeatAudit>>,
    /// **E7r1 R4** — the composed `[tacsim.recovery]` block. `None` is the disabled
    /// default: `@recovery` still registers and answers "not enabled on this server"
    /// (E5c deviation 1), which is also what keeps the rule-1 allowlist tripwire able
    /// to see the verb in a default composition.
    recovery: Option<recovery::RecoveryConfig>,
    /// **Doc 45 cut AP.1** — how an operation's notice reaches its eligible defenders
    /// ([`notice`]). `None` says the line to a connected defender and keeps nothing.
    defender_notice: Option<Arc<DefenderNoticeFn>>,
    /// **Doc 50 cut OP.0** — the owner's answer to a close-only objective ([`probe`]). `None`
    /// leaves every such objective unanswered, so it waits and pages at its close.
    close_probe: Option<Arc<dyn CloseProbe>>,
    /// **Doc 53 Q-53-36** — whose ship a unit is ([`captain`]). `None` leaves every ship without a
    /// captain, so only staff commit her.
    captain: Option<CaptainFn>,
}

impl CampaignModule {
    /// A fresh module with no formation authority wired — which makes
    /// `@force/create` refuse every kind, the fail-closed default.
    #[must_use]
    pub fn new() -> CampaignModule {
        CampaignModule::default()
    }

    /// **The composition seam formation kinds arrive through** (OPEN 4), on
    /// `IndustryModule::with_recipes`' shape: the implementation lives at the
    /// composition root and reads the ruleset's own store, so `mush-campaign`
    /// gains no ruleset edge and `tacsim` gains no campaign edge.
    /// **The composition seam the seat audit arrives through** (E7c10 B3), on
    /// `with_formation_kinds`' / `SimulationModule::with_accounts`' shape: the
    /// implementation lives at the composition root beside `AccountIdentity`'s,
    /// the row never becomes a world document, and unwired is fail-closed.
    #[must_use]
    pub fn with_seat_audit(mut self, audit: Arc<dyn mush_core::SeatAudit>) -> CampaignModule {
        self.seat_audit = Some(audit);
        self
    }

    /// Hand in the composed `[tacsim.recovery]` policy (**E7r1 R4**).
    ///
    /// The composition root maps `tacsim::TacsimRecoveryConfig` into this
    /// crate's own type, exactly as `IndustryModule::with_recipes` and
    /// `with_formation_kinds` do — `mush-campaign` takes no ruleset edge, and
    /// `cargo tree -p mush-campaign` is the test.
    #[must_use]
    pub fn with_recovery(mut self, cfg: recovery::RecoveryConfig) -> CampaignModule {
        self.recovery = Some(cfg);
        self
    }

    /// **The composition seam an operation's notice leaves through** (doc 45 cut AP.1;
    /// Q-45-15, Q-45-17), on [`CampaignModule::with_formation_kinds`]' shape: the composition
    /// root's function queues the line for a defender who is not connected and posts the
    /// letter, so `mush-campaign` takes no edge to a mail module, to the reconnect queue or to
    /// any field host.
    #[must_use]
    pub fn with_defender_notice(mut self, post: Arc<DefenderNoticeFn>) -> CampaignModule {
        self.defender_notice = Some(post);
        self
    }

    /// **The composition seam a close-only objective is answered through** (doc 50 cut OP.0;
    /// Q-50-57 item 3), on [`CampaignModule::with_formation_kinds`]' shape: the composition root
    /// builds the [`CloseProbe`] over the owner's public API, so `mush-campaign` takes no ruleset
    /// edge.
    #[must_use]
    pub fn with_close_probe(mut self, probe: Arc<dyn CloseProbe>) -> CampaignModule {
        self.close_probe = Some(probe);
        self
    }

    /// **The composition seam that says who commands a ship** (doc 53 Q-53-36), so that her captain
    /// can commit her to an operation of their own.
    #[must_use]
    pub fn with_captain(mut self, captain: CaptainFn) -> CampaignModule {
        self.captain = Some(captain);
        self
    }

    #[must_use]
    pub fn with_formation_kinds(
        mut self,
        authority: Arc<dyn FormationAuthority>,
    ) -> CampaignModule {
        self.formation_kinds = Some(authority);
        self
    }
}

impl GameModule for CampaignModule {
    fn name(&self) -> &'static str {
        NS
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        // K8.5: classify BEFORE the first `reg.command`. `commands::register`
        // opens with its own `classify_commands` per group and restores
        // `LegacyPostImage` last; this one covers the module's own first call and
        // makes the requirement local rather than remembered.
        reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
        let mut store = CampaignStore::default();
        store.set_authority(self.formation_kinds.clone());
        reg.state(store);
        // ONE Coarse pull-tick, on housing's shape. No `schedule_source`, no
        // observer, no `WorldEvent` subscription — see the crate header.
        reg.tick(
            TICK_TAG,
            TickCadence::Coarse(std::time::Duration::from_secs(TICK_PERIOD_SECS)),
            Arc::new(tick::tick),
        )?;
        // E7c10 B3: the audit holder, carried in world state so the seat
        // commands reach it synchronously. Unwired = fail closed.
        // E7r1 R4/R3: the composed `[tacsim.recovery]` block, carried in world state
        // so `@recovery` and the tick arm reach it synchronously. Unwired is the
        // disabled default — **fail closed**: an unwired provider grants nothing and
        // says so out loud.
        reg.state(recovery::RecoveryPolicy::new(
            self.recovery.clone().unwrap_or_default(),
        ));
        reg.state(match self.seat_audit.clone() {
            Some(audit) => seatstate::SeatAuditHolder::new(audit),
            None => seatstate::SeatAuditHolder::unwired(),
        });
        // Doc 45 cut AP.1: the notice's way out, carried in world state so the tick reaches
        // it. Unwired, a connected defender is told and nothing is queued or mailed.
        reg.state(match self.defender_notice.clone() {
            Some(post) => DefenderNotice::new(post),
            None => DefenderNotice::default(),
        });
        // Doc 50 cut OP.0: the close probe, carried in world state so the tick reaches it.
        // Unwired, a close-only objective waits and pages at its close.
        reg.state(match self.close_probe.clone() {
            Some(probe) => CloseProbes::new(probe),
            None => CloseProbes::default(),
        });
        // Doc 53 Q-53-36: who commands a ship.
        reg.state(captain::Captains(self.captain));
        // E7r1 R3: `@recovery`, in its own classified group (K8.5), and the module
        // default restored after it.
        recoverycmd::register(reg)?;
        commands::register(reg)?;
        // E7c10 B8: cut 10's five verbs, in two classified groups, with
        // `LegacyPostImage` restored last (K8.5).
        seatcmd::register(reg)?;
        // Doc 53 unit CL.45a: the panel feed that a client asks for.
        panel::register(reg)?;
        Ok(())
    }

    fn on_world_loaded(
        &mut self,
        ctx: &mut ModuleCtx<'_>,
        data: ModuleBootData,
    ) -> Result<(), ModError> {
        let mut store = store::load(data.kv);
        store.set_authority(self.formation_kinds.clone());
        store.hydrate_kinds(ctx.w);
        let now = ctx.w.world_ic_now().at;
        let cooldown_secs = self
            .recovery
            .as_ref()
            .map_or(recovery::RECOVERY_COOLDOWN_SECS, |cfg| cfg.cooldown_secs);
        let dropped_grants = store
            .prune_recovery_grants(now, cooldown_secs, |id| {
                mush_sim::relay::cover_voided(ctx.w, id)
            })
            .len();
        if dropped_grants > 0 {
            tracing::warn!(
                dropped_grants,
                retained = recovery::MAX_RETAINED_RECOVERY_RECORDS,
                "campaign: the recovery grant book was over its retention ring; the oldest \
                 expired ENDED grants were left on disk and not hydrated"
            );
        }
        let held: Vec<store::HeldDoc> = store.held().to_vec();
        let held_overflow = store.held_overflow();
        let unknown: Vec<(OperationId, Vec<String>)> = store
            .operations()
            .filter(|doc| !doc.runtime.unknown_consumers.is_empty())
            .map(|doc| {
                (
                    doc.id(),
                    doc.runtime
                        .unknown_consumers
                        .iter()
                        .map(ToString::to_string)
                        .collect(),
                )
            })
            .collect();
        {
            let slot = ctx
                .w
                .module_state_mut::<CampaignStore>()
                .ok_or_else(|| ModError::msg("campaign: state slot missing"))?;
            *slot = store;
        }
        // The world still boots. A document that could not be decoded is HELD, not
        // deleted — it may be the only record of a live money hold's purpose — and
        // its subject is marked with a level-2 page carrying the command.
        for doc in held {
            tracing::error!(
                target: "campaign",
                subject = %doc.key,
                runbook = %format!(
                    "the campaign document {} could not be decoded and is held, not deleted; \
                     inspect it in the store and repair or remove it, then reboot",
                    doc.key
                ),
                error = %doc.error,
                "campaign: a document was refused on load and is held (level 2)"
            );
        }
        // B14: past `MAX_HELD_DOCUMENTS` the list stops growing, and cut 9 dropped
        // the 65th refused document with no counter and no log — so staff were told
        // about 64 of them and silently not about the rest, which is exactly the
        // failure mode that can make a bond-bearing document invisible. The overflow
        // is counted and paged once.
        if held_overflow > 0 {
            tracing::error!(
                target: "campaign",
                subject = "campaign:held-overflow",
                runbook = %format!(
                    "{held_overflow} further campaign document(s) were refused on load beyond \
                     the {} this build lists; none was deleted and every allocator is still \
                     floored past them. Repair the listed ones and reboot to see the next batch",
                    store::MAX_HELD_DOCUMENTS
                ),
                "campaign: more documents were refused than the held list carries (level 2)"
            );
        }
        // A stored consumer id this build does not know fails CLOSED: the
        // operation keeps it, can never reach `Resolved`, and pages once.
        for (id, ids) in unknown {
            tracing::error!(
                target: "campaign",
                subject = %format!("op:{}", id.0),
                runbook = %format!(
                    "operation {id} stores consumer id(s) {} that this build does not know; run \
                     the build that knows them, or abandon it with `@op/resolve {id}=abort`",
                    ids.join(", ")
                ),
                "campaign: an operation stores an unknown consumer id (level 2)"
            );
        }
        Ok(())
    }
}
