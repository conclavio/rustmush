//! # mush-core
//!
//! The synchronous heart of rustmush: the in-RAM [`World`], the object
//! model (objects, attributes, flags, locks, zones), and the IC game clock.
//!
//! Design ground rules (see `docs/PLAN.md`):
//!
//! - **No I/O, no async, no locks.** `World` is plain data plus methods; at
//!   runtime a single task owns it outright, and in tests it is driven
//!   directly. Nothing in this crate's public API mentions tokio.
//! - **All mutation goes through `World` methods**, which maintain every
//!   inverse index (contents/exits, player names, zone membership), stamp
//!   `modified`, and record dirty ids for the persistence layer.
//! - **Ids are never recycled** ([`obj::ObjId`] is monotonic; destroyed
//!   objects leave tombstones), so a stale dbref can never alias a new
//!   object.
//!
//! On top of the foundation sit the command layer:
//!
//! - [`perm`] — centralized permission checks (`controls`, `can_examine`,
//!   power/role gating); handlers never inline flag math.
//! - [`output`] — [`Audience`]/[`Outbox`] plus view builders emitting
//!   `mush-proto` types **directly** (treaty ruling 1: no parallel event
//!   enum in core).
//! - [`matchit`] — the single classic-precedence name resolver
//!   (`me`/`here`/`#dbref`/`*player`/inventory/location/exits/prefix/
//!   `2nd sword`).
//! - [`cmd`] — [`CommandSpec`]/[`Registry`]/[`dispatch`], implementing the
//!   treaty ruling 5 pipeline (prefix chars → alias stage → HOME → exits →
//!   command table → Huh).
//! - [`commands`] — the core MUSH command set, registered via
//!   [`register_core_commands`].
//! - [`module`] — the merged module API (treaty ruling 4): [`GameModule`]
//!   and [`Registrar`] (commands, alias stages, marker flags, attr
//!   namespaces, ticks, hooks, observers, state slots, panel feeds, query
//!   handlers, job queues, script-api reservations, migrations), module
//!   persistence ops ([`ModuleOp`]), scenes ([`SceneId`], the tactics seam),
//!   and the input-context stack.
//!
//! And the async seam (still fully sync in here — the tokio loop lives in
//! `mushd`):
//!
//! - [`engine`] — [`Engine`]/[`Inbound`]/[`Effects`]/[`WorldCommand`]: the
//!   step function the world task drives, connection bookkeeping, and the
//!   typed re-entry path for async completions (treaty ruling 3).
//! - [`sched`] — the pure min-heap [`Scheduler`] behind `@wait` and module
//!   ticks.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(clippy::unwrap_used, clippy::panic)]

pub mod account;
pub mod action;
pub mod action_state;
pub mod action_window;
pub mod attr;
pub mod authoritative;
pub mod behavior;
mod checked_wire;
pub mod clock;
pub mod clock_provider;
pub mod cmd;
pub mod communication;
pub use communication::{RelayRepresentation, TransportRefusal};
pub mod commands;
pub mod composed;
pub mod connection_completion;
pub mod contact;
pub mod continuation;
pub mod control;
pub mod core_delivery;
pub mod core_exchange;
pub mod core_output;
pub mod core_sale;
pub mod decision;
pub mod decision_source;
pub mod depth;
pub mod durable_schedule;
pub mod engine;
pub mod flags;
pub mod geology_key;
pub mod ledger;
pub mod lock;
pub mod matchit;
pub mod mechanics;
pub mod module;
pub mod moved_observer;
pub mod obj;
mod object_read;
pub mod offer;
pub mod onboarding;
pub mod output;
pub mod panel_changes;
pub mod panel_offers;
pub mod panel_wire;
pub mod participant;
pub mod perm;
pub mod physical_transition;
pub mod read_count;
pub mod read_service;
pub mod request;
pub mod reserved_shell;
pub mod resolution;
pub mod resource;
pub mod resource_provider;
pub mod sched;
pub mod schedule_source;
pub mod sensor;
pub mod submission_observation;
pub mod world;

pub use connection_completion::{ConnectionCompletion, ConnectionCompletionHandle};
pub use continuation::{ContinuationHandle, MAX_CONTINUATION_DELEGATES};

pub use account::{AccountId, AccountIdentity, SeatAudit};
pub use action::{
    ActionAttemptMetadata, ActionAttemptMetadataError, ActionError, ActionErrorBuildError,
    ActionErrorCode, ActionInvocation, ActionInvocationDraft, ActionLifecycle, ActionMetadataError,
    ActionOfferId, ActionProvider, ActionProviderDispatchError, ActionProviderEntry,
    ActionProviderLookupError, ActionProviderPrepareError, ActionProviderRegistry,
    ActionProviderRegistryBuilder, ActionProviderRegistryError, ActionReceiptMetadata,
    ActionReceiptMetadataError, AuthoritativeActionOutput, AuthorityGuard, AuthorityGuardContext,
    AuthorityGuardKind, AuthorityGuardValidator, AuthorityGuardValidatorEntry,
    AuthorityGuardValidatorLookupError, AuthorityGuardValidatorRegistry,
    AuthorityGuardValidatorRegistryBuilder, AuthorityGuardValidatorRegistryError, AuthorityWitness,
    AuthorityWitnessError, AuthorityWitnessRequest, CanonicalHash, CanonicalHashError,
    CascadeError, CausalMetadataError, CausalTriggerQueue, CommitToken, ContactId, FixedHexIdError,
    GuardRevalidation, GuardRevalidationError, GuardSet, GuardSetBuildError, IdempotencyKey,
    IdempotencyKeyText, IdempotencyKeyTextError, IdempotencyScope, IngressEnvelope, IngressPayload,
    IngressSurfaceVersion, MAX_ACTION_ERROR_BYTES, MAX_ACTION_PARAMETER_BYTES,
    MAX_ACTION_PROVIDERS, MAX_ACTION_PROVIDERS_PER_OWNER, MAX_ACTION_REVISIONS, MAX_ACTION_TARGETS,
    MAX_AUTHORITY_GUARDS, MAX_AUTHORITY_VALIDATORS, MAX_AUTHORITY_VALIDATORS_PER_OWNER,
    MAX_CASCADE_BYTES, MAX_CASCADE_OPERATIONS, MAX_CASCADE_TRIGGERS, MAX_GUARD_SET_BYTES,
    MAX_IDEMPOTENCY_KEY_BYTES, MAX_INGRESS_LINE_BYTES, MAX_INGRESS_PAYLOAD_BYTES,
    MAX_REVISION_VALIDATORS, MAX_REVISION_VALIDATORS_PER_OWNER, MAX_SEMANTIC_EVENTS,
    MAX_TRIGGER_DEPTH, PerceivedRef, PreparedAuthoritativeAction, PreparedCausalRef,
    PreparedEventId, PreparedTrigger, PreparedTriggerDraft, PrincipalId,
    ProviderRegistrationOrdinal, ReceiptProjectionError, ReceiptProjectionTable, RequestUid,
    ResolvedActionInvocation, RevisionKey, RevisionKind, RevisionMismatch, RevisionSet,
    RevisionSetError, RevisionStamp, RevisionValidator, RevisionValidatorContext,
    RevisionValidatorEntry, RevisionValidatorLookupError, RevisionValidatorRegistry,
    RevisionValidatorRegistryBuilder, RevisionValidatorRegistryError, SameCommitTrigger,
    ScopedIdempotencyKey, ServerGuardSetBuilder, SubjectKey, TriggerEnqueue, TriggerHandlerId,
    TriggerIdentity, TriggerWork,
};
pub use action_state::bay_refit_protocol;
pub use action_state::licence_term;
pub use action_state::player_wait;
pub use action_state::{
    ACTION_STATE_PERSISTENCE_ROOT, ActionStateBootRecord, ActionStateError, ActionStateSnapshot,
    ActionStateStore, ActionTxn, ActionTxnLimits, CanonicalStateBytes, DetachedTypedState,
    FamilyScanGate, MAX_ACTION_BUNDLE_BYTES, MAX_ACTION_MUTATION_OPERATIONS,
    MAX_ACTION_STATE_BOOT_BYTES, MAX_ACTION_STATE_BOOT_RECORDS, MAX_ACTION_STATE_RECORD_BYTES,
    MAX_STATE_FAMILIES, MAX_STATE_FAMILIES_PER_OWNER, MAX_STATE_FAMILY_DELEGATES,
    MAX_STATE_FAMILY_SCAN_RECORDS, MAX_STATE_KEY_BYTES, ModuleActionState,
    ModuleActionStateReadError, PreparedInstallation, PreparedRecord, PreparedTxn,
    StateFamilyDescriptor, StateFamilyDescriptorError, StateFamilyHandle, StateFamilyId,
    StateFamilyPage, StateFamilyRegistry, StateFamilyRegistryBuilder, StateFamilyRegistryError,
    StateFamilyScanEntry, StateKey, StateKeyCodec, StateValueDecoder, StateValueSerializer,
    StateValueValidator, TypedStateLens, is_action_state_persistence_key,
};
pub use action_window::{
    ActionWindow, ActionWindowDraft, ActionWindowError, ActionWindowGuardValidator, ActionWindowId,
    ActionWindowPhase, ActionWindowRecord, ActionWindowStateCodec, MAX_WINDOW_CAPACITY,
    MAX_WINDOW_CATCH_UP, MAX_WINDOW_INPUT_OPERATIONS, MAX_WINDOW_INPUT_RECORD_BYTES,
    MAX_WINDOW_OPERATION_RECEIPTS, MAX_WINDOW_ORDER_KEY_PARTS, MAX_WINDOW_RECORD_BYTES,
    WINDOW_RECORD_ENVELOPE_BYTES, WINDOW_TERMINAL_RESERVE_BYTES, WindowDriveCause,
    WindowDriveDecision, WindowIntent, WindowIntentSlot, WindowMode, WindowMutationReceipt,
    WindowMutationResult, WindowOrderKey, WindowRestartPolicy, WindowTimeoutPolicy,
    WindowTransition, action_window_state_family_descriptor,
};
pub use attr::{Attr, AttrFlags, AttrMap, AttrValue, UncasedName, fold_detail_keyword};
pub use authoritative::{
    AuthoritativeBundle, AuthoritativeBundleDraft, AuthoritativeBundleError, AuthoritativeKey,
    AuthoritativeKeyError, AuthoritativeLedgerWrite, AuthoritativeLedgerWriteError,
    AuthoritativeSemanticEvent, DurableOutboxIntent, MAX_AUTHORITATIVE_BUNDLE_BYTES,
    MAX_AUTHORITATIVE_DEFINITIONS, MAX_AUTHORITATIVE_REPLAY_WRITES, MAX_AUTHORITATIVE_WITNESSES,
    MAX_DURABLE_OUTBOX_INTENTS, MAX_DURABLE_OUTBOX_PAYLOAD_BYTES, ReplayWrite,
};
pub use behavior::{
    BINDING_SCHEMA_VERSION, BehaviorBinding, BehaviorCommand, BehaviorCommandHandler, BehaviorId,
    BehaviorIdError, BehaviorRegError, BehaviorResolution, BehaviorSpec, BehaviorTarget, ChannelId,
    CommandReach, DestroyGate, DestroyPolicy, DetachGate, MAX_CARRIED_SCAN,
    resolve_behavior_command,
};
pub use clock::{
    CivilDate, ClockArithmeticError, ClockMismatch, ClockRef, ClockStamp, GameClock,
    MAX_SKIP_IC_SECS, MAX_WORLD_TIME_RATE, MAX_WORLD_TIMELINE_EPOCHS, MIN_WORLD_TIME_RATE,
    SKIP_IC_SECS_PER_STEP, Season, TimeOfDay, WORLD_TIMELINE_EPOCH_PREFIX, WORLD_TIMELINE_HEAD_KEY,
    WORLD_TIMELINE_NAMESPACE, WORLD_TIMELINE_STATE_KEY, WorldClockCheckpoint, WorldClockFreeze,
    WorldClockFreezeKind, WorldClockReanchor, WorldClockSkip, WorldTimeline,
    WorldTimelineChangeError, WorldTimelineEpoch, WorldTimelineError, WorldTimelineHead,
    WorldTimelinePersistenceError, WorldTimelineState, world_timeline_epoch_key,
    world_timeline_persistence_ops, world_timeline_state_op,
};
pub use clock_provider::{
    ClockProvider, ClockProviderContext, ClockProviderFailure, ClockProviderKey, ClockProviderKind,
    ClockProviderRegistry, ClockProviderRegistryBuilder, ClockProviderRegistryError,
    ClockReadError, DomainClockProvider, MAX_CLOCK_PROVIDERS, MAX_CLOCK_PROVIDERS_PER_OWNER,
    SceneClockProvider,
};
pub use cmd::{
    AliasOutcome, AliasStage, ArgShape, CmdError, CommandCompatibility, CommandFallback,
    CommandGate, CommandHandler, CommandSpec, Ctx, HelpTopic, LookupErr, ParsedArgs, Registry,
    RegistryError, SceneClass, SwitchSet, dispatch,
};
pub use commands::movement::{TraversalRefusal, authorize_traversal};
pub use commands::{
    can_emit, event_subject, ignore_list, is_ignoring, narrative_actor, register_core_commands,
    sees_spoof_source, spoof_for_listener,
};
pub use contact::{
    ContactGuardValidator, ContactLifecycle, ContactState, ContactStateCodec, ContactStateDraft,
    ContactStateError, MAX_CONTACT_AUDIENCE, MAX_CONTACT_BYTES, contact_state_family_descriptor,
};
pub use control::{
    ControlHandoff, ControlHandoffDraft, ControlLeaseError, ControlLeaseGuardValidator,
    ControlLeaseKey, ControlLeaseState, ControlLeaseStateCodec, MAX_CONTROL_LEASE_BYTES,
    control_lease_state_family_descriptor,
};
pub use decision::{
    DEFAULT_DECISION_ATTEMPTS, DecisionActionBinding, DecisionAdmission, DecisionAdmissionIndex,
    DecisionAttemptAudit, DecisionAttemptFailureKind, DecisionAttemptTransition,
    DecisionAttribution, DecisionCancellationTransition, DecisionCaptureDraft,
    DecisionCaptureError, DecisionCaptureFamilies, DecisionCapturePlan, DecisionCaptureSink,
    DecisionCause, DecisionCompactionTransition, DecisionCompletionFence, DecisionControllerId,
    DecisionError, DecisionFallbackReason, DecisionFallbackTransition, DecisionId, DecisionKeyRing,
    DecisionLeaseTransition, DecisionOfferProjection, DecisionPrompt, DecisionPromptRecord,
    DecisionPromptStateCodec, DecisionResolvingTransition, DecisionResponse, DecisionSecret,
    DecisionSecretError, DecisionTargetWitnessKeys, DecisionTerminalOutcome,
    DecisionTerminalReceipt, DecisionTerminalReceiptStateCodec, DecisionTerminalTransition,
    DecisionToken, DecisionWake, DecisionWitnessCaptureError, DecisionWitnessKeys,
    DecisionWorkerLease, FallbackPolicyRef, MAX_DECISION_ATTEMPTS, MAX_DECISION_BRIDGE_DEFINITIONS,
    MAX_DECISION_CONTEXT_BYTES, MAX_DECISION_MAILBOX_IDS, MAX_DECISION_OFFERS,
    MAX_DECISION_PENDING_BYTES, MAX_DECISION_PROMPT_BYTES, MAX_DECISION_PROVIDER_WORKERS,
    MAX_DECISION_RECOVERY_PAGE, MAX_DECISION_RESPONSE_BYTES, MAX_DECISION_SECRET_VERSIONS,
    MAX_DECISION_TARGET_WITNESSES, MAX_DECISION_TARGETS, MAX_DECISION_TERMINAL_RECEIPT_BYTES,
    MAX_DECISION_TOTAL_BYTES, MAX_DECISION_WAKE_BYTES, MAX_NONTERMINAL_DECISIONS,
    MAX_NONTERMINAL_DECISIONS_PER_ACTOR, MAX_NONTERMINAL_DECISIONS_PER_CONTROLLER, PendingDecision,
    PendingDecisionStateCodec, PendingDecisionStatus, PendingOfferWitness, PendingTargetWitness,
    ProjectedDecisionContext, decision_prompt_state_family_descriptor,
    decision_terminal_receipt_state_family_descriptor, pending_decision_state_family_descriptor,
};
pub use decision_source::{
    DecisionAttemptIngressError, DecisionAttemptPlan, DecisionAttemptPlanError,
    DecisionAttributionAdapter, DecisionCancellationIngressError, DecisionCancellationPlan,
    DecisionCancellationPlanError, DecisionCompactionCandidate, DecisionCompactionError,
    DecisionCompactionPlan, DecisionDispatchCandidate, DecisionDispatchPlan,
    DecisionFallbackAdapter, DecisionFallbackCandidate, DecisionFallbackSelection,
    DecisionFallbackSelectionError, DecisionFallbackTriggerCandidate, DecisionFallbackTriggerError,
    DecisionFallbackTriggerPlan, DecisionFallbackTriggerPlanError, DecisionLeaseIngressError,
    DecisionReconciliationCandidate, DecisionResolvingIngressError, DecisionResolvingPlan,
    DecisionResolvingPlanError, DecisionResponseIngressError, DecisionResponseResolution,
    DecisionResponseResolveError, DecisionSourceCandidateError, DecisionSourceCursor,
    DecisionSourcePage, DecisionSourcePlanError, DecisionSourceRegistry,
    DecisionSourceRegistryBuilder, DecisionSourceRegistryError, DecisionSourceScanError,
    DecisionStatusCensus, DecisionTerminalIngressError, DecisionTerminalPlan,
    DecisionTerminalPlanError, MAX_DECISION_LEASE_DURATION, MAX_DECISION_SOURCES,
    decision_attempt_ingress, decision_cancellation_ingress, decision_compaction_ingress,
    decision_fallback_trigger_ingress, decision_lease_ingress, decision_resolving_ingress,
    decision_terminal_ingress,
};
pub use depth::{MAX_DOC_DEPTH, depth_of_json_text, depth_of_lock, depth_of_value};
pub use durable_schedule::{
    DurableSchedule, DurableScheduleDraft, DurableScheduleError, DurableScheduleStateCodec,
    MAX_SCHEDULE_CATCH_UP, ScheduleAdvance, ScheduleCatchUpOrder, ScheduleDriveCause,
    ScheduleEvaluation, ScheduleGap, ScheduleId, ScheduleOccurrence, ScheduleRestartPolicy,
    ScheduleState, durable_schedule_state_family_descriptor,
};
pub use engine::{
    AUTHORITATIVE_SUBMIT_QUEUE_MAX, AuthoritativeSubmit, ControlMsg, Deferred, DisconnectKind,
    Effect, Effects, Engine, Inbound, ModuleComposition, QueuedDecisionCapture,
    StagePreparedActionError, StagedAction, StagedActionAdmissionError, StepOutcome, WorldCommand,
    register_engine_commands,
};
pub use flags::{Flags, Powers, Privileges, Role};
pub use geology_key::{
    GeologyBoot, GeologyMac, GeologySecret, GeologySecretError, MAX_GEOLOGY_SECRET_VERSIONS,
};
pub use ledger::{
    BreachKind, ChunkFloors, ContiguityBreach, DEFAULT_ARCHIVE_PAGE_CHUNKS, Ledger,
    LedgerAppendError, LedgerApplyError, LedgerChunk, LedgerChunkOf, LedgerDoc, LedgerEntry,
    LedgerEntryOf, LedgerHistory, LedgerReadError, LedgerRestoreError, LedgerRestoreReport,
    MAX_LEDGER_LOG_ID_BYTES, MAX_RESTORE_BREACH_DETAILS, PreparedLedgerAppend, archive_page_range,
    chunk_key, inspect_ledger, inspect_ledger_from, is_log_key, is_sealed_chunk, parse_chunk,
    parse_chunk_key, read_cold_range, recent_sealed, scan_contiguity, scan_contiguity_from,
    typed_entries,
};
pub use lock::{
    LockExpr, LockParseError, LockType, MAX_LOCK_EXPR_DEPTH, MAX_LOCK_INDIRECTS, MAX_LOCK_NODES,
    MAX_LOCK_PARSE_FRAMES, MAX_LOCK_STEPS, eval_lock, glob_match, parse_lock,
};
pub use matchit::{MatchErr, is_nearby, match_object};
pub use mechanics::{
    BridgeDescriptor, BridgeEntry, BridgeKey, BridgeLookupError, BridgeRegistry,
    BridgeRegistryBuilder, BridgeRegistryError, CanonicalEncodingError, CanonicalId,
    CanonicalIdError, DefinitionDescriptor, DefinitionDescriptorError, DefinitionDigest,
    DefinitionDigestError, DefinitionEntry, DefinitionId, DefinitionKey, DefinitionKind,
    DefinitionLocator, DefinitionLookupError, DefinitionMigrationDescriptor, DefinitionMigrationFn,
    DefinitionMigrationRegistry, DefinitionMigrationRegistryBuilder, DefinitionRef,
    DefinitionRegistry, DefinitionRegistryBuilder, DefinitionRegistryError,
    DefinitionRegistrySummary, DefinitionValidationContext, DefinitionValidator, IncidentId,
    IncidentState, InteractionRoute, MAX_BOOT_REPORT_DETAILS, MAX_MECHANICS_OWNERS,
    MAX_RECOVERY_SUBJECTS, MAX_RULES_VALUE_BYTES, MechanicalOwnerFreeze, MechanicalOwnerReadiness,
    MechanicalOwnerReadinessError, MechanicalState, MechanicsLimits, MigrationError, MigrationPlan,
    MigrationPlanSummary, MigrationStep, ModuleBootReport, OwnerId, RecoveryIncident,
    RecoveryIncidentError, RecoveryIncidentSummary, RecoveryReason, RecoveryScope,
    RecoverySeverity, RecoverySubject, RulesValue, RulesValueError, canonical_json_bytes,
    canonical_json_bytes_with_limit,
};
pub use module::{
    AMBIENT_IC_TIME_KEY, AbilityCall, AsyncCompletion, BOOT_MANIFEST_FORMAT, BOOT_MANIFEST_KEY,
    BootManifest, ConnTransition, ContextOutcome, DiscordInteraction, DiscordInteractionHandler,
    EventHook, GameModule, GeologyInstaller, HookPoint, HookReadContext, InputContext,
    InterfaceAbility, InterfaceAbilityProvider, InterfaceError, InterfaceReply, JobQueueSpec,
    MAX_AMBIENT_BYTES, MAX_AMBIENT_KEYS, MAX_INTERFACE_REPLY_BYTES, MAX_MODULE_KEY_BYTES,
    MAX_MODULE_NAMESPACE_BYTES, MAX_STORE_READ_BYTES, MAX_STORE_READ_KEYS, Migration, ModError,
    ModuleBootData, ModuleCtx, ModuleOp, ModuleWrite, OffLoopEgressReceiver, OffLoopSimulationHost,
    PanelFeedHandle, Perceive, PersistDelegation, QueryHandler, RecoveryReporter, Registrar,
    RelayRefusal, RelaySpeaker, ReplyAudience, STORE_READ_STALE_SECS, STORE_READ_TIMEOUT_MS, Scene,
    SceneId, StackedContext, StateSlotDenied, StoreReadCompletion, StoreReadError, StoreReadResult,
    TickCadence, TickHandler, WakeHandle, WeatherQuery, WorldEvent, WorldEventKind, WorldObserver,
    WxSnapshot, apply_store_read_completion, can_perceive, is_concealed, perceives_via,
    room_ambient,
};
pub use obj::{GOD, LIMBO, Obj, ObjId, ObjKind};
pub use offer::{
    ActionPresentation, InternalOffer, InternalOfferDraft, LegalActionProjectionError,
    LegalActionQuery, LegalActionResolutionError, LegalActionSubjectError,
    MAX_OFFER_SECRET_VERSIONS, MAX_PROJECTED_ACTION_CHANNELS, MAX_PROJECTED_ACTION_CHOICES,
    MAX_PROJECTED_ACTION_PARAMETERS, MAX_PROJECTED_ACTION_TEXT_BYTES,
    MAX_PROJECTED_LEGAL_ACTION_BYTES, MAX_PROJECTED_LEGAL_ACTION_SET_BYTES,
    MAX_PROJECTED_LEGAL_ACTIONS, OfferBuildError, OfferExecutionContext, OfferKeyRing,
    OfferResolveError, OfferRouteId, OfferRouteTable, OfferSecret, OfferSecretError,
    OfferSubmission, ProjectedLegalAction, ProjectedLegalActionSink, ProjectedParameter,
    ProjectedParameterKind, ProjectedParameterSchema, ProjectedTargetSchema, ProjectionScopeId,
    ProviderOfferDraft, ResolvedAuthoritativeOffer,
};
pub use onboarding::OnboardingConfig;
pub use output::{
    Audience, ConnId, DeliveryClass, DeliveryOutcome, OUTPUT_PREFIX_TAG, OUTPUT_SUFFIX_TAG, Outbox,
    contents_shown, exits_shown, name_span, obj_ref, room_view, spoken,
};
pub use panel_changes::PanelSectionHandle;
pub use panel_offers::{OfferBody, OfferEnd, OfferVerb, PanelOffer};
pub use resolution::{
    MAX_RESOLUTION_DEFINITIONS, MAX_RESOLUTION_DRAWS, MAX_RESOLUTION_SECRET_VERSIONS,
    MAX_RESOLUTION_STREAMS, MAX_RNG_REJECTION_ATTEMPTS, PrepareContextError, PrepareCtx,
    PreparedResolution, RecordedDraw, RecordedDrawValue, ResolutionKeyRing, ResolutionRecord,
    ResolutionRecordError, ResolutionRng, ResolutionRngError, ResolutionSecret,
    ResolutionSecretError, RngAlgorithmVersion,
};
pub use resource::{
    BoundedScalar, EffectDuration, EffectInstance, EffectInstanceError, EffectInstanceId,
    EffectTarget, MAX_EFFECT_STACKS, MAX_RESERVATION_BOOK_BYTES, MAX_RESERVATION_BOOK_RECORDS,
    MAX_RESOURCE_RESERVATIONS, ReservationAvailabilityError, ReservationBook, ReservationBookError,
    ReservationBookId, ReservationBookStateCodec, ReservationError, ReservationId,
    ReservationRecord, ReservationReplacement, ReservationState, ResourceOperation, ResourceRef,
    ResourceValueError, checked_resource_availability, reservation_book_state_family_descriptor,
};
pub use resource_provider::{
    EffectProvider, EffectProviderResultMismatch, EffectReadError, MAX_RESOURCE_EFFECT_PROVIDERS,
    MAX_RESOURCE_EFFECT_PROVIDERS_PER_OWNER, ResourceEffectProviderRegistry,
    ResourceEffectProviderRegistryBuilder, ResourceEffectProviderRegistryError, ResourceProvider,
    ResourceProviderContext, ResourceProviderFailure, ResourceProviderKey, ResourceReadError,
    ResourceSnapshot,
};
pub use sched::{
    MAX_PENDING_ENTRIES_PER_INSPECTION, MAX_SCHEDULED_FIRES_PER_STEP, PendingEntrySnapshot,
    ScheduledKind, Scheduler, TimerId,
};
pub use schedule_source::{
    MAX_SCHEDULE_SOURCE_SCAN_RECORDS, MAX_SCHEDULE_SOURCES, MAX_SCHEDULE_SOURCES_PER_OWNER,
    ScheduleActionAdapter, ScheduleActionDraft, ScheduleActionIngressError,
    ScheduleActionPlanError, ScheduleAdvanceAdmissionError, ScheduleCandidateError,
    ScheduleSourceCursor, ScheduleSourceKey, ScheduleSourcePage, ScheduleSourceRegistry,
    ScheduleSourceRegistryBuilder, ScheduleSourceRegistryError, ScheduleSourceScanError,
    ScheduledActionCandidate, ScheduledActionPlan, schedule_scan_clock_is_skippable,
    scheduled_action_ingress,
};
pub use sensor::{
    CONTACT_TTL, ContactLedgerRow, ContactLedgerState, MAX_CONTACT_LEDGER_ROWS,
    MAX_CONTACTS_PER_OBSERVER, MAX_INTENT_AUDIENCE, MAX_OBSERVATIONS_PER_PASS, ObservationIntent,
    ObservationIntentError, ObservationIntentWire, ObservationKind, ObservationOp, ObserverRef,
    SensorPolicy, SensorPolicyHandle, bounded_pass,
};
pub use world::{
    ChannelGrant, CommandSubjectLink, MAX_CONTAINMENT_DEPTH, OutputBrackets, SessionStat, World,
    WorldError,
};
