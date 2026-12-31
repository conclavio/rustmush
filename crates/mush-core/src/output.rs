//! The output pipeline: audiences, the [`Outbox`], and view builders.
//!
//! Per treaty ruling 1 the core emits [`mush_proto`] types **directly** —
//! there is no parallel event enum here. Handlers queue
//! `(Audience, OutputEvent)` pairs into an [`Outbox`]; the (future) world
//! task resolves game audiences (room → actor list) and the session layer
//! resolves actors → live connections (treaty ruling 2). In tests the outbox
//! is simply inspected.

use mush_proto::{
    ExitRef, MAX_NOTICE_TEXT_BYTES, NoticeAction, NoticeSeverity, ObjRef, OutputEvent, RichText,
    RoomView, SmolStr, Span,
};

use crate::cmd::{CmdError, Registry};
use crate::engine::Deferred;
use crate::flags::{Flags, Powers};
use crate::module::perceives_via;
use crate::obj::{GOD, ObjId, ObjKind};
use crate::perm;
use crate::world::World;

/// Durability relationship of presentation or external work produced by one
/// world step. The driver uses this tag after persistence; it never infers a
/// commit claim from event text or a command name.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum DeliveryClass {
    /// Release only after the step's authoritative write is acknowledged.
    OnCommit,
    /// Commit-bound output reconstructible from durable state, such as a
    /// panel keyframe.
    Recoverable,
    /// Delivery represented in a durable outbox. K3 adds dequeue receipts;
    /// K0 treats it as commit-bound.
    DurableOutbox,
    /// Non-authoritative status/transport output that makes no commit claim.
    BestEffort,
    /// A refusal/failure response released only when the step aborts (or no
    /// authoritative write was attempted).
    OnAbort,
    /// Released with the step's LAST batch on every outcome: with the step on
    /// a `NoWrite`, after the ack on a committing step whether it committed or
    /// aborted. What a per-line `OUTPUTSUFFIX` rides in (16b cut AP.4, 16c
    /// `N20`), and nothing else: the world task's before-ack partitions hold
    /// it with the step's `OnCommit` sends, so it closes everything the line
    /// answered, the `Set.` of a committing write and the refusal of an
    /// aborted one alike.
    Trailer,
}

/// Durable disposition of the world step that produced a queue.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum DeliveryOutcome {
    /// The step produced no authoritative write, so its ordinary output is
    /// immediately final.
    NoWrite,
    /// The exact write was acknowledged.
    Committed,
    /// Persistence deterministically refused or lost the write.
    Aborted,
}

impl DeliveryClass {
    /// Whether an item in this class may be released for `outcome`.
    #[must_use]
    pub const fn releases_on(self, outcome: DeliveryOutcome) -> bool {
        match outcome {
            DeliveryOutcome::NoWrite => true,
            DeliveryOutcome::Committed => !matches!(self, Self::OnAbort),
            DeliveryOutcome::Aborted => {
                matches!(self, Self::BestEffort | Self::OnAbort | Self::Trailer)
            }
        }
    }
}

/// Connection id, allocated by the session layer. The core only needs an
/// opaque handle to address one specific connection (pre-login prompts,
/// per-connection routing); `mush-session` owns allocation and delivery.
pub type ConnId = u64;

/// The [`RichText`] tag of a connection's `OUTPUTPREFIX` line (16b cut AP.4,
/// 16c `N20`): a `Sys` event addressed to that one connection, pushed by
/// `Engine::step` first in every typed line's step, `BestEffort`.
pub use mush_proto::OUTPUT_PREFIX_TAG;

/// The [`RichText`] tag of a connection's `OUTPUTSUFFIX` line (16b cut AP.4):
/// pushed by `Engine::step` last in every typed line's step, after its drain,
/// as a [`DeliveryClass::Trailer`].
pub use mush_proto::OUTPUT_SUFFIX_TAG;

/// The reserved relay sink staff-facing lines go to (interface programme D5):
/// `+request` filings and staff alerts are published here as well, and the
/// gateway's Discord bridge posts them to `[discord].staff_channel_id` as the
/// bot. Not a comsys channel name; a channel so named would collide.
pub const STAFF_RELAY_SINK: &str = "staff-alerts";

/// Who should receive an event.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Audience {
    /// One specific connection (pre-auth, panel hydration).
    Conn(ConnId),
    /// Every connection attached to one actor.
    Actor(ObjId),
    /// Everyone in a room, minus the excluded actors (usually the one who
    /// already got a personalized line).
    Room {
        /// The room whose occupants should hear it.
        room: ObjId,
        /// Actors in the room who should *not* receive the event.
        exclude: Vec<ObjId>,
        /// The occupant this room line *reveals* — its perception subject
        /// (M11). The fan-out skips a recipient who cannot
        /// [perceive](crate::module::can_perceive) this subject. `None` for
        /// lines that name no one (weather, panels) — delivered to the whole
        /// room. Movement/arrival/departure/take/drop/give/connect lines set
        /// it to the acting mover so a concealed actor's echoes are gated even
        /// though they ride an *unattributed* [`OutputEvent::Narrative`]
        /// (`actor: None`) — the subject travels in the routing layer, so the
        /// wire event is byte-for-byte unchanged when no hook is registered.
        /// Attributed speech (say/pose/`@emit`) leaves this `None` and is
        /// gated via [`crate::commands::event_subject`] on the event instead.
        subject: Option<ObjId>,
    },
    /// Every connection on the game (`@wall`, shutdown notices).
    All,
    /// A named relay sink outside the world (interface programme D4): a
    /// comsys channel flagged `relay` publishes each line here as well, and
    /// the gateway's Discord bridge mirrors it to the mapped Discord channel.
    /// Not a character, so no perception gate applies — the flag is the
    /// staff's declaration that the channel is public to the relay.
    Relay(mush_proto::SmolStr),
}

/// An ordered queue of `(Audience, OutputEvent)` pairs collected while a
/// command runs. Draining and delivery belong to the caller.
///
/// The outbox also carries the command's **deferred work side-queue**
/// ([`Outbox::defer`]): handlers are sync and cannot reach the effects
/// queue or the scheduler directly, so they describe async work / timers
/// as [`Deferred`] values here and
/// [`Engine::step`](crate::engine::Engine::step) routes them after the
/// handler returns.
#[derive(Debug, Default)]
pub struct Outbox {
    events: Vec<(Audience, OutputEvent)>,
    // Parallel storage preserves the long-standing `events()`/`take()` API
    // while giving the persistence driver typed entries.
    classes: Vec<DeliveryClass>,
    deferred: Vec<Deferred>,
    /// How much of `deferred` is **pinned** — non-truncatable by a failing
    /// handler. See [`Outbox::pin_deferred`].
    deferred_pin: usize,
    /// The actors whose authoritative submission already sits in the
    /// **engine's** queue from an earlier drain (doc 18 cut IC8, IC5's
    /// residual): [`Engine::fire_due`](crate::engine::Engine::fire_due) and
    /// (doc 18 cut IC10) [`Engine::step`](crate::engine::Engine::step) note
    /// them before anything runs and clear the note after their one
    /// `drain_deferred`, so a tick acting as a principal — or a command that
    /// stages one, the market's lot sell arm — can ask
    /// [`authoritative_pending`](Self::authoritative_pending) before it
    /// submits and defer or refuse instead of drawing the back-pressure
    /// refusal.
    pending_authoritative: std::collections::BTreeSet<ObjId>,
}

impl Outbox {
    /// An empty outbox.
    #[must_use]
    pub fn new() -> Outbox {
        Outbox::default()
    }

    /// Queue an event for an arbitrary audience.
    pub fn push(&mut self, audience: Audience, event: OutputEvent) {
        self.push_classified(DeliveryClass::OnCommit, audience, event);
    }

    /// Queue an event with an explicit durability relationship.
    pub fn push_classified(
        &mut self,
        class: DeliveryClass,
        audience: Audience,
        event: OutputEvent,
    ) {
        self.events.push((audience, event));
        self.classes.push(class);
    }

    /// Queue an event to a single actor.
    pub fn to_actor(&mut self, actor: ObjId, event: OutputEvent) {
        self.push(Audience::Actor(actor), event);
    }

    /// Queue an event to a single connection.
    pub fn to_conn(&mut self, conn: ConnId, event: OutputEvent) {
        self.push(Audience::Conn(conn), event);
    }

    /// Queue non-authoritative connection/status output that never claims a
    /// mutation committed.
    pub fn best_effort_to_conn(&mut self, conn: ConnId, event: OutputEvent) {
        self.push_classified(DeliveryClass::BestEffort, Audience::Conn(conn), event);
    }

    /// Queue a connection's per-line suffix (16b cut AP.4): class
    /// [`DeliveryClass::Trailer`], released with the step's last batch on
    /// every outcome. `Engine::step` alone calls it, after the step's drain.
    pub fn trailer_to_conn(&mut self, conn: ConnId, event: OutputEvent) {
        self.push_classified(DeliveryClass::Trailer, Audience::Conn(conn), event);
    }

    /// Queue an error-styled, non-authoritative diagnostic to one actor.
    ///
    /// Use this for transient/runtime truth that remains useful regardless of
    /// whether the step's unrelated authoritative writes commit (for example,
    /// refusing one more entry from an in-memory scheduler queue).
    pub fn best_effort_error(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.push_classified(
            DeliveryClass::BestEffort,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::tag("error", msg)),
        );
    }

    /// Queue an event to everyone in `room` except `exclude`. The line names
    /// no perception subject in the routing layer (attributed speech is gated
    /// via its event actor; see [`Audience::Room`]).
    pub fn to_room(&mut self, room: ObjId, exclude: Vec<ObjId>, event: OutputEvent) {
        self.push(
            Audience::Room {
                room,
                exclude,
                subject: None,
            },
            event,
        );
    }

    /// Queue a room line that *reveals* `subject` — the acting mover of an
    /// unattributed narrative (movement/arrival/departure/take/drop/give/
    /// connect). The M11 fan-out skips any recipient who cannot
    /// [perceive](crate::module::can_perceive) `subject`, so a concealed
    /// actor's echoes are gated. Byte-for-byte identical to [`to_room`](Self::to_room)
    /// when no `Perceive` hook is registered (the subject only affects routing).
    pub fn to_room_from(
        &mut self,
        room: ObjId,
        exclude: Vec<ObjId>,
        subject: ObjId,
        event: OutputEvent,
    ) {
        self.push(
            Audience::Room {
                room,
                exclude,
                subject: Some(subject),
            },
            event,
        );
    }

    /// Queue an event to everyone connected.
    pub fn to_all(&mut self, event: OutputEvent) {
        self.push(Audience::All, event);
    }

    /// Queue a [`OutputEvent::Sys`] line to one actor, tagged `tag`
    /// (`"error"`, `"system"`, …).
    pub fn sys_to_actor(&mut self, actor: ObjId, tag: &str, msg: impl Into<String>) {
        self.to_actor(actor, OutputEvent::Sys(RichText::tag(tag, msg)));
    }

    /// Queue a [`OutputEvent::Sys`] line tagged `tag` in which each of
    /// `commands` is marked as the game's own offer
    /// ([`mush_proto::OFFER_TAG`]). Clients make buttons only from marked
    /// commands, so a line a player wrote never becomes one.
    pub fn offer_to_actor<S: AsRef<str>>(
        &mut self,
        actor: ObjId,
        tag: &str,
        msg: &str,
        commands: &[S],
    ) {
        self.to_actor(
            actor,
            OutputEvent::Sys(RichText::with_offers(tag, msg, commands)),
        );
    }

    /// Queue a [`OutputEvent::Sys`] line that prints another person's `words`
    /// between the game's own `before` and `after`. The words are marked
    /// ([`mush_proto::PLAYER_TEXT_TAG`]), so no client reads a command, a price
    /// or a state from them.
    /// `author` is who wrote them, where the line names them to this reader anyway.
    pub fn player_text_to_actor(
        &mut self,
        actor: ObjId,
        tag: &str,
        before: &str,
        words: &str,
        after: &str,
        author: Option<ObjRef>,
    ) {
        self.to_actor(
            actor,
            OutputEvent::Sys(RichText::with_player_text(
                tag, before, words, after, author,
            )),
        );
    }

    /// Queue a [`OutputEvent::Notice`] to one actor — the unified notification
    /// surface (interface plan I11): the web toast/tray, the TUI status count,
    /// the line-mode inline notice. The server owns `severity` (rule 5);
    /// `category` groups it (`"page"`, `"mention"`, `"alert"`, …); `action`
    /// is an optional `(label, prefill)` the client offers as a one-tap
    /// Prefill (D-I-18), never a bare mutation. The text is bounded to
    /// [`MAX_NOTICE_TEXT_BYTES`] on a char boundary; the id comes from a
    /// process-monotonic counter (RAM-only — clients clear on rehydrate, so a
    /// restart may remint); `now_ms` is the wall clock in Unix milliseconds
    /// (`World::now()` is seconds — callers multiply, as comsys does).
    /// Delivered like the line it accompanies (same class as `to_actor`), so
    /// a notice never outruns or outlives what it announces.
    pub fn notice_to_actor(
        &mut self,
        actor: ObjId,
        now_ms: i64,
        severity: NoticeSeverity,
        category: &'static str,
        text: impl Into<RichText>,
        action: Option<(&str, &str)>,
    ) {
        static NEXT_NOTICE_ID: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
        let id = NEXT_NOTICE_ID.fetch_add(1, std::sync::atomic::Ordering::Relaxed) + 1;
        let text = Self::bound_notice_text(text.into());
        self.to_actor(
            actor,
            OutputEvent::Notice {
                id,
                severity,
                category: SmolStr::new_static(category),
                text,
                action: action.map(|(label, prefill)| NoticeAction {
                    label: label.to_string(),
                    prefill: prefill.to_string(),
                }),
                ts: now_ms,
            },
        );
    }

    /// [`notice_to_actor`](Self::notice_to_actor) at `Info` severity.
    pub fn notice_info_to_actor(
        &mut self,
        actor: ObjId,
        now_ms: i64,
        category: &'static str,
        text: impl Into<RichText>,
        action: Option<(&str, &str)>,
    ) {
        self.notice_to_actor(actor, now_ms, NoticeSeverity::Info, category, text, action);
    }

    /// [`notice_to_actor`](Self::notice_to_actor) at `Warn` severity.
    pub fn notice_warn_to_actor(
        &mut self,
        actor: ObjId,
        now_ms: i64,
        category: &'static str,
        text: impl Into<RichText>,
        action: Option<(&str, &str)>,
    ) {
        self.notice_to_actor(actor, now_ms, NoticeSeverity::Warn, category, text, action);
    }

    /// [`notice_to_actor`](Self::notice_to_actor) at `Urgent` severity.
    pub fn notice_urgent_to_actor(
        &mut self,
        actor: ObjId,
        now_ms: i64,
        category: &'static str,
        text: impl Into<RichText>,
        action: Option<(&str, &str)>,
    ) {
        self.notice_to_actor(
            actor,
            now_ms,
            NoticeSeverity::Urgent,
            category,
            text,
            action,
        );
    }

    /// Cut a notice's text to [`MAX_NOTICE_TEXT_BYTES`] on a char boundary.
    fn bound_notice_text(mut text: RichText) -> RichText {
        let mut left = MAX_NOTICE_TEXT_BYTES;
        for span in &mut text.0 {
            let whole = span.text.len();
            span.text.truncate(span.text.floor_char_boundary(left));
            // Nothing follows a cut.
            left = if span.text.len() < whole {
                0
            } else {
                left - whole
            };
        }
        text
    }

    /// Queue an error line (`Sys` tagged `"error"`) to one actor.
    pub fn error(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.push_classified(
            DeliveryClass::OnAbort,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::tag("error", msg)),
        );
    }

    /// Queue an error line ([`error`](Self::error)) that marks `command` in it as
    /// the game's own offer ([`mush_proto::OFFER_TAG`]).
    pub fn error_offer(&mut self, actor: ObjId, line: &str, command: &str) {
        self.push_classified(
            DeliveryClass::OnAbort,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::with_offers("error", line, &[command])),
        );
    }

    /// Queue `e` as the error line ([`error`](Self::error)) its actor reads.
    pub fn cmd_error(&mut self, actor: ObjId, e: CmdError) {
        match e {
            CmdError::Offer { line, command } => self.error_offer(actor, &line, &command),
            CmdError::PlayerText(words) => self.push_classified(
                DeliveryClass::OnAbort,
                Audience::Actor(actor),
                // The empty span in front keeps the line an error for the clients.
                OutputEvent::Sys(RichText::tag("error", "").span(Span::player_text(words, None))),
            ),
            e => self.error(actor, e.to_string()),
        }
    }

    /// Queue an error-styled line whose truth depends on the step committing.
    ///
    /// Use this for a diagnostic that accompanies a successful mutation (for
    /// example, disabling a faulty script). Unlike [`error`](Self::error), it
    /// is withheld on authoritative abort and released after the exact write
    /// receipt. A step that produced no write releases it immediately.
    pub fn error_on_commit(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.push_classified(
            DeliveryClass::OnCommit,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::tag("error", msg)),
        );
    }

    /// Queue explanatory failure detail to one actor without styling it as
    /// the terminal error.  A handler may emit several of these and then
    /// return `Err`; dispatch preserves them while discarding any speculative
    /// success presentation from that handler.
    pub fn abort_info(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.push_classified(
            DeliveryClass::OnAbort,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::tag("system", msg)),
        );
    }

    /// Queue an informational line (`Sys` tagged `"system"`) to one actor.
    pub fn info(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.sys_to_actor(actor, "system", msg);
    }

    /// Queue a non-authoritative informational line to one actor.
    ///
    /// It is `BestEffort` on purpose (E7c2 fold R11): it is **not** withheld by
    /// the durable-ack gate and must never be mistaken for a confirmation, so it
    /// may only ever say that something was received — never that it happened.
    pub fn best_effort_info(&mut self, actor: ObjId, msg: impl Into<String>) {
        self.push_classified(
            DeliveryClass::BestEffort,
            Audience::Actor(actor),
            OutputEvent::Sys(RichText::tag("system", msg)),
        );
    }

    /// Defer async work or a timer (routed by the engine after the current
    /// handler returns — see the type-level docs).
    pub fn defer(&mut self, deferred: Deferred) {
        self.deferred.push(deferred);
    }

    /// The deferred work queued so far, in push order.
    #[must_use]
    pub fn deferred(&self) -> &[Deferred] {
        &self.deferred
    }

    /// Replace the note of actors whose authoritative submission is already
    /// queued in the engine (doc 18 cut IC8). Only the engine calls it — its
    /// `fire_due` and (doc 18 cut IC10) its `step`: once with the engine
    /// queue's keys before anything runs, once with nothing after the drain.
    pub fn note_pending_authoritative(&mut self, actors: impl IntoIterator<Item = ObjId>) {
        self.pending_authoritative = actors.into_iter().collect();
    }

    /// Whether `actor` already has an authoritative submission in flight that
    /// a second one would collide with (doc 18 cut IC8): either one the engine
    /// queued on an earlier drain (the noted set), or one this outbox already
    /// carries as a [`Deferred::AuthoritativeSubmit`] for the same actor, which
    /// the coming drain would fan out with. A tick that acts as a principal
    /// asks before it submits and defers on `true`.
    ///
    /// It does **not** see a principal's own `@wait` line that fires later in
    /// the same `fire_due` slice than the asker; that one still fans out with
    /// the asker's submission (the recorded residual).
    #[must_use]
    pub fn authoritative_pending(&self, actor: ObjId) -> bool {
        self.pending_authoritative.contains(&actor)
            || self.deferred.iter().any(|d| match d {
                Deferred::AuthoritativeSubmit(request) => request.actor == actor,
                Deferred::ObservedAuthoritativeSubmit(request) => request.actor() == actor,
                _ => false,
            })
    }

    /// Whether the engine's authoritative submit queue is full for a new
    /// actor (doc 18 cut IC14 row 2): the number of **distinct** actors in
    /// the noted set (exactly the engine queue's keys at the note) together
    /// with the actor of every ordinary or observed authoritative submission
    /// this outbox already carries is at least
    /// [`AUTHORITATIVE_SUBMIT_QUEUE_MAX`](crate::engine::AUTHORITATIVE_SUBMIT_QUEUE_MAX).
    ///
    /// It mirrors [`authoritative_pending`](Self::authoritative_pending)'s
    /// two sources: in `fire_due` several handlers run before the one drain
    /// (the TacSim executor sells as up to eight pilots in one fire, `@wait`
    /// lines fire there too), and each one's deferred submission lands in
    /// this same outbox, which the noted snapshot cannot see. The drain
    /// admits in deferred order, so a submission whose actor is not yet
    /// counted is refused exactly when that count has reached the cap. A
    /// command that moves money before its leg is staged asks first.
    ///
    /// Outside a note (a boot hook, a test with no engine) the noted set is
    /// empty and only this outbox's deferred submissions count — the same
    /// honest blind spot `authoritative_pending` has.
    #[must_use]
    pub fn authoritative_queue_full(&self) -> bool {
        let mut actors: std::collections::BTreeSet<ObjId> = self.pending_authoritative.clone();
        for d in &self.deferred {
            match d {
                Deferred::AuthoritativeSubmit(request) => {
                    actors.insert(request.actor);
                }
                Deferred::ObservedAuthoritativeSubmit(request) => {
                    actors.insert(request.actor());
                }
                _ => {}
            }
        }
        actors.len() >= crate::engine::AUTHORITATIVE_SUBMIT_QUEUE_MAX
    }

    /// Pin the deferred-work queued **so far** as non-truncatable: a later
    /// [`truncate_deferred`](Self::truncate_deferred) can only discard entries
    /// pushed after this call.
    ///
    /// The one caller is a **terminal commit** — `mush_canon::commit`, which
    /// appends to the chronicle, then synchronously runs observers that may
    /// mutate the world and queue writes of their own. Dispatch does not roll
    /// RAM back when a handler returns `Err`, only the deferred queue, so
    /// truncating a terminal commit's writes leaves RAM claiming something the
    /// store never received — canon recorded, an economy contract settled, and
    /// neither on disk. Pinning makes "committed" mean the same thing on both
    /// sides. Everything queued *after* the pin is still discarded normally.
    pub fn pin_deferred(&mut self) {
        self.deferred_pin = self.deferred.len();
    }

    /// How much of the deferred queue is pinned (see
    /// [`pin_deferred`](Self::pin_deferred)).
    #[must_use]
    pub fn deferred_pin(&self) -> usize {
        self.deferred_pin
    }

    /// Truncate the deferred-work side-queue back to `len` entries — or to the
    /// [pin](Self::pin_deferred), whichever is longer.
    /// Dispatch uses this to discard everything a **failed** handler
    /// deferred (persistence ops, timers, effects) — an `Err` return must
    /// not half-commit the handler's queued writes.
    pub fn truncate_deferred(&mut self, len: usize) {
        self.deferred.truncate(len.max(self.deferred_pin));
    }

    /// Drain the deferred-work side-queue, leaving it empty. (Separate from
    /// [`Outbox::take`]: events go to delivery, deferred work goes to the
    /// engine's effects queue and scheduler.)
    pub fn take_deferred(&mut self) -> Vec<Deferred> {
        self.deferred_pin = 0;
        std::mem::take(&mut self.deferred)
    }

    /// The queued events, in emission order.
    #[must_use]
    pub fn events(&self) -> &[(Audience, OutputEvent)] {
        &self.events
    }

    /// Durability classes parallel to [`events`](Self::events).
    #[must_use]
    pub fn classes(&self) -> &[DeliveryClass] {
        &self.classes
    }

    /// Drain typed events in emission order.
    pub fn take_classified(&mut self) -> Vec<(DeliveryClass, Audience, OutputEvent)> {
        debug_assert_eq!(self.events.len(), self.classes.len());
        let events = std::mem::take(&mut self.events);
        let classes = std::mem::take(&mut self.classes);
        classes
            .into_iter()
            .zip(events)
            .map(|(class, (audience, event))| (class, audience, event))
            .collect()
    }

    /// Truncate emitted events and their durability tags together. Dispatch
    /// uses this to discard partial success presentation from a handler that
    /// ultimately returns an error.
    pub fn truncate(&mut self, len: usize) {
        self.events.truncate(len);
        self.classes.truncate(len);
    }

    /// Roll a failed handler back to `len`, retaining only suffix output whose
    /// class is explicitly safe to release on abort.  This keeps useful,
    /// ordered refusal diagnostics while ensuring partial success messages
    /// cannot escape a handler that ultimately failed.
    pub fn retain_abort_since(&mut self, len: usize) {
        debug_assert_eq!(self.events.len(), self.classes.len());
        debug_assert!(len <= self.events.len());

        let suffix_events: Vec<_> = self.events.drain(len..).collect();
        let suffix_classes: Vec<_> = self.classes.drain(len..).collect();
        for (class, event) in suffix_classes.into_iter().zip(suffix_events) {
            if class.releases_on(DeliveryOutcome::Aborted) {
                self.classes.push(class);
                self.events.push(event);
            }
        }
    }

    /// Reclassify [`DeliveryClass::OnAbort`] events from `len..` as
    /// [`DeliveryClass::BestEffort`].
    ///
    /// Used by batched scheduler dispatch (`Engine::fire_due`) when an
    /// individual scheduled item (such as a `CommandContinuation` or `WaitCmd`)
    /// refused or failed without queuing any durable write of its own: its
    /// synchronous refusal must still reach the actor even if another unrelated
    /// timer in the same `fire_due` batch commits a write (`DeliveryOutcome::Committed`
    /// drops `OnAbort`).
    pub(crate) fn promote_on_abort_to_best_effort_since(&mut self, len: usize) {
        debug_assert_eq!(self.events.len(), self.classes.len());
        debug_assert!(len <= self.classes.len());
        for class in &mut self.classes[len..] {
            if *class == DeliveryClass::OnAbort {
                *class = DeliveryClass::BestEffort;
            }
        }
    }

    /// Drain the queue, leaving the outbox empty.
    pub fn take(&mut self) -> Vec<(Audience, OutputEvent)> {
        debug_assert_eq!(self.events.len(), self.classes.len());
        self.classes.clear();
        std::mem::take(&mut self.events)
    }

    /// Number of queued events.
    #[must_use]
    pub fn len(&self) -> usize {
        self.events.len()
    }

    /// Whether nothing has been queued.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.events.is_empty()
    }
}

/// The semantic span tag for an object kind (`"player"`, `"npc"`, `"exit"`,
/// `"room"`, `"thing"`). Renderers resolve these to theme colors / CSS.
#[must_use]
pub fn kind_tag(kind: ObjKind) -> &'static str {
    match kind {
        ObjKind::Room => "room",
        ObjKind::Exit => "exit",
        ObjKind::Thing => "thing",
        ObjKind::Player => "player",
        ObjKind::Npc => "npc",
    }
}

/// The display name of an object: for exits, the primary (first `;`-segment)
/// name; `"nothing"` for missing objects.
#[must_use]
pub fn display_name(w: &World, id: ObjId) -> String {
    match w.get(id) {
        Some(o) => primary_name(&o.name).to_string(),
        None => "nothing".to_string(),
    }
}

/// The primary segment of a possibly `;`-aliased name (`"north;n"` →
/// `"north"`).
#[must_use]
pub fn primary_name(name: &str) -> &str {
    name.split(';').next().unwrap_or(name).trim()
}

/// A wire [`ObjRef`] (`{id: "#5", name: "sword"}`) for an object.
#[must_use]
pub fn obj_ref(w: &World, id: ObjId) -> ObjRef {
    ObjRef::new(id.to_string(), display_name(w, id))
}

/// What `speaker` says, for an event that names them as its `actor`: marked as a person's words
/// ([`mush_proto::PLAYER_TEXT_TAG`]), but for an NPC, whose words are the game's.
#[must_use]
pub fn spoken(w: &World, speaker: ObjId, words: &str) -> RichText {
    if w.get(speaker).is_some_and(|o| o.kind == ObjKind::Npc) {
        RichText::plain(words)
    } else {
        Span::player_text(words, None).into()
    }
}

/// A [`Span`] carrying the object's display name, semantically tagged by
/// its kind — the building block for MUSH-style narrative lines.
#[must_use]
pub fn name_span(w: &World, id: ObjId) -> Span {
    match w.get(id) {
        Some(o) => Span::tagged(kind_tag(o.kind), primary_name(&o.name)),
        None => Span::plain("nothing"),
    }
}

/// Whether `room` shows `looker` anything of what is in it: a `DARK` room does not, and an `OPAQUE` one
/// only from **inside**. Both are waived for whoever controls the room or holds `SEE_HIDDEN`.
/// [`contents_shown`] asks it before it looks at each thing.
#[must_use]
pub fn room_shows_contents(w: &World, looker: ObjId, room: ObjId) -> bool {
    let Some(r) = w.get(room) else { return false };
    let inside = w.get(looker).and_then(|o| o.location) == Some(room);
    let hidden = r.flags.contains(Flags::DARK) || (r.flags.contains(Flags::OPAQUE) && !inside);
    !hidden || perm::has_power(w, looker, Powers::SEE_HIDDEN) || perm::controls(w, looker, room)
}

/// What `looker` sees in `room`, in the order of its contents: the one rule for who and what a room
/// shows. The render ([`room_view`]) and every feed of a room's people ask it. `perceives` is
/// [`can_perceive`](crate::module::can_perceive) for this looker, as the caller reaches it.
///
/// - a `DARK` room hides its contents entirely;
/// - an `OPAQUE` room hides contents from lookers **outside** it;
/// - `DARK` objects are omitted individually;
/// - `GOING` husks never appear;
/// - all of the above but the last are waived when the looker controls the room/object
///   or holds the `SEE_HIDDEN` power;
/// - a player who is not connected is omitted, for staff too;
/// - an occupant the looker cannot perceive (the M11 per-observer projection gate) is
///   omitted — a free pass with no `Perceive` hook registered.
#[must_use]
pub fn contents_shown(
    w: &World,
    looker: ObjId,
    room: ObjId,
    perceives: impl Fn(ObjId) -> bool,
) -> Vec<ObjId> {
    let Some(r) = w.get(room) else {
        return Vec::new();
    };
    if !room_shows_contents(w, looker, room) {
        return Vec::new();
    }
    let see_hidden = perm::has_power(w, looker, Powers::SEE_HIDDEN);
    let shown = |c: ObjId| {
        let Some(o) = w.get(c) else { return false };
        if c == looker || o.flags.contains(Flags::GOING) {
            return false;
        }
        // Disconnected players stay in the room (they don't leave on
        // logout) but are hidden from the `look` listing — nobody wants a
        // room that reads as crowded with logged-off people, and this
        // drops system objects like God from every room. NPCs are always
        // present. Not waived for staff: a staffer wanting to see who's
        // offline here uses `examine`, which lists raw contents.
        if o.kind == ObjKind::Player && !w.is_connected(c) {
            return false;
        }
        if o.flags.contains(Flags::DARK) && !see_hidden && !perm::controls(w, looker, c) {
            return false;
        }
        perceives(c)
    };
    r.contents.iter().copied().filter(|&c| shown(c)).collect()
}

/// The exits of `room` that `looker` sees there, in order: the one rule for the ways a room shows.
/// `GOING` exits never appear. `DARK` ones are omitted unless the looker controls them or holds the
/// `SEE_HIDDEN` power.
#[must_use]
pub fn exits_shown(w: &World, looker: ObjId, room: ObjId) -> Vec<ObjId> {
    let see_hidden = perm::has_power(w, looker, Powers::SEE_HIDDEN);
    let shown = |e: ObjId| {
        w.get(e).is_some_and(|o| {
            !o.flags.contains(Flags::GOING)
                && (!o.flags.contains(Flags::DARK) || see_hidden || perm::controls(w, looker, e))
        })
    };
    let exits = w.exits_of(room).iter().copied();
    exits.filter(|&e| shown(e)).collect()
}

/// Build the structured room render for `looker` looking at `room`
/// (`None` if the room does not exist).
///
/// Its contents are [`contents_shown`], its exits [`exits_shown`].
///
/// `lens` is the caller's typed-state reach: the one room-render path hands
/// over the dispatching command's live store, so a `Perceive` hook that reads
/// a typed family answers the render the same way it answers the live
/// fan-out. A caller with no store names the reason.
#[must_use]
pub fn room_view(
    reg: &Registry,
    w: &World,
    looker: ObjId,
    room: ObjId,
    lens: crate::action_state::TypedStateLens<'_>,
) -> Option<RoomView> {
    let r = w.get(room)?;

    // What the packs write is God's. Any other description is a person's, who can be a tenant.
    let desc = w
        .attr(room, "desc")
        .and_then(|a| Some((a.owner, a.as_text()?)));
    let desc = match desc {
        None => RichText::plain("You see nothing special."),
        Some((GOD, text)) => RichText::plain(text),
        Some((_, text)) => Span::player_text(text, None).into(),
    };

    let hooks = reg.hooks(crate::module::HookPoint::Perceive);
    let contents = contents_shown(w, looker, room, |c| {
        perceives_via(hooks, w, looker, c, lens)
    })
    .into_iter()
    .map(|c| obj_ref(w, c))
    .collect();

    let mut exits = Vec::new();
    for e in exits_shown(w, looker, room) {
        let Some(o) = w.get(e) else { continue };
        let mut segs = o.name.split(';').map(str::trim).filter(|s| !s.is_empty());
        let name = segs.next().unwrap_or("").to_string();
        let mut aliases: Vec<String> = segs.map(str::to_string).collect();
        aliases.extend(o.aliases.iter().map(|a| a.to_string()));
        exits.push(ExitRef { name, aliases });
    }

    let zone = r
        .zone
        .and_then(|z| w.get(z))
        .map(|zo| ObjRef::new(zo.id.to_string(), zo.name.clone()));

    // Structured ambience (weather, scene, the IC clock) for a client's room
    // band; the `LookRendered` prose lines still follow the `Room` event for
    // line mode (interface plan I1, D-I-4).
    let ambient = crate::module::room_ambient(reg, w, looker, room, lens);

    Some(RoomView {
        name: r.name.clone(),
        id: room.to_string(),
        desc,
        contents,
        exits,
        zone,
        ambient,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::attr::Attr;
    use crate::obj::{GOD, LIMBO};

    /// A store-less lens for the assertions below: these tests pin the answer
    /// a caller gets when it has no typed state at all, which is exactly the
    /// answer the old store-less twins handed out by default.
    const DETACHED: crate::action_state::TypedStateLens<'static> =
        crate::action_state::TypedStateLens::Detached(
            crate::action_state::DetachedTypedState::Test,
        );

    fn setup() -> (World, ObjId, ObjId) {
        let mut w = World::new_minimal();
        let nick = w.create(ObjKind::Player, "Nick", GOD, Some(LIMBO)).unwrap();
        let hall = w.create(ObjKind::Room, "Hall", GOD, None).unwrap();
        (w, nick, hall)
    }

    /// Doc 18 cut IC8: the seam a tick asks before it acts as a principal
    /// answers from the engine's noted queue and from this outbox's own
    /// deferred submissions, and forgets the note once it is cleared.
    #[test]
    fn ic8_authoritative_pending_sees_the_engine_queue_and_this_outbox() {
        use crate::mechanics::{
            DefinitionDigest, DefinitionId, DefinitionKey, DefinitionKind, DefinitionRef, OwnerId,
        };
        let noted = ObjId(11);
        let deferring = ObjId(12);
        let other = ObjId(13);
        let mut out = Outbox::new();
        out.note_pending_authoritative([noted]);
        let action = DefinitionRef::new(
            DefinitionKey::new(
                OwnerId::new("toy").unwrap(),
                DefinitionKind::new("action").unwrap(),
                DefinitionId::new("toy_act").unwrap(),
            ),
            1,
            DefinitionDigest::from_bytes([7; 32]),
        )
        .unwrap();
        out.defer(Deferred::AuthoritativeSubmit(Box::new(
            crate::engine::AuthoritativeSubmit {
                actor: deferring,
                action,
                subject: crate::action::PerceivedRef::SelfActor,
                targets: Vec::new(),
                parameters: serde_json::json!({}),
                key: crate::action::IdempotencyKeyText::parse_canonical("toy.key").unwrap(),
            },
        )));
        assert!(
            out.authoritative_pending(noted),
            "the engine's queue is seen"
        );
        assert!(out.authoritative_pending(deferring), "this outbox is seen");
        assert!(!out.authoritative_pending(other));
        out.note_pending_authoritative([]);
        assert!(!out.authoritative_pending(noted), "the note is cleared");
        assert!(out.authoritative_pending(deferring));
    }

    #[test]
    fn outbox_helpers_and_take() {
        let mut out = Outbox::new();
        assert!(out.is_empty());
        out.error(ObjId(2), "nope");
        out.info(ObjId(2), "fine");
        out.to_room(
            LIMBO,
            vec![ObjId(2)],
            OutputEvent::Sys(RichText::plain("x")),
        );
        assert_eq!(out.len(), 3);
        match &out.events()[0] {
            (Audience::Actor(a), OutputEvent::Sys(t)) => {
                assert_eq!(*a, ObjId(2));
                assert_eq!(t.to_plain_text(), "nope");
                assert_eq!(t.spans()[0].tag.as_deref(), Some("error"));
            }
            other => panic!("unexpected: {other:?}"),
        }
        match &out.events()[1] {
            (_, OutputEvent::Sys(t)) => {
                assert_eq!(t.spans()[0].tag.as_deref(), Some("system"));
            }
            other => panic!("unexpected: {other:?}"),
        }
        let drained = out.take();
        assert_eq!(drained.len(), 3);
        assert!(out.is_empty());
    }

    #[test]
    fn classified_output_preserves_order_and_legacy_take_clears_tags() {
        let mut out = Outbox::new();
        out.push_classified(
            DeliveryClass::BestEffort,
            Audience::Conn(7),
            OutputEvent::Sys(RichText::plain("status")),
        );
        out.info(ObjId(2), "committed");
        out.error_on_commit(ObjId(2), "committed error");
        out.error(ObjId(2), "aborted");
        assert_eq!(
            out.classes(),
            &[
                DeliveryClass::BestEffort,
                DeliveryClass::OnCommit,
                DeliveryClass::OnCommit,
                DeliveryClass::OnAbort,
            ]
        );

        let classified = out.take_classified();
        assert_eq!(classified.len(), 4);
        assert_eq!(classified[0].0, DeliveryClass::BestEffort);
        assert_eq!(classified[1].0, DeliveryClass::OnCommit);
        assert_eq!(classified[2].0, DeliveryClass::OnCommit);
        assert_eq!(classified[3].0, DeliveryClass::OnAbort);
        assert!(out.is_empty());
        assert!(out.classes().is_empty());

        out.info(ObjId(2), "legacy");
        assert_eq!(out.take().len(), 1);
        assert!(out.classes().is_empty());
    }

    #[test]
    fn deterministic_abort_releases_only_failure_or_non_authoritative_output() {
        for class in [
            DeliveryClass::OnCommit,
            DeliveryClass::Recoverable,
            DeliveryClass::DurableOutbox,
        ] {
            assert!(!class.releases_on(DeliveryOutcome::Aborted));
            assert!(class.releases_on(DeliveryOutcome::Committed));
        }
        assert!(DeliveryClass::BestEffort.releases_on(DeliveryOutcome::Aborted));
        assert!(DeliveryClass::OnAbort.releases_on(DeliveryOutcome::Aborted));
        assert!(!DeliveryClass::OnAbort.releases_on(DeliveryOutcome::Committed));
    }

    /// 16b cut AP.4: a `Trailer` (a connection's `OUTPUTSUFFIX`) is released
    /// on every outcome, and the four older classes answer as they did.
    #[test]
    fn ap4_a_trailer_releases_on_every_outcome_and_the_old_classes_are_unchanged() {
        let outcomes = [
            DeliveryOutcome::NoWrite,
            DeliveryOutcome::Committed,
            DeliveryOutcome::Aborted,
        ];
        for outcome in outcomes {
            assert!(DeliveryClass::Trailer.releases_on(outcome), "{outcome:?}");
        }
        let table = [
            (DeliveryClass::OnCommit, [true, true, false]),
            (DeliveryClass::Recoverable, [true, true, false]),
            (DeliveryClass::DurableOutbox, [true, true, false]),
            (DeliveryClass::BestEffort, [true, true, true]),
            (DeliveryClass::OnAbort, [true, false, true]),
        ];
        for (class, answers) in table {
            for (outcome, answer) in outcomes.into_iter().zip(answers) {
                assert_eq!(class.releases_on(outcome), answer, "{class:?} {outcome:?}");
            }
        }
        let mut out = Outbox::new();
        out.trailer_to_conn(7, OutputEvent::Sys(RichText::tag(OUTPUT_SUFFIX_TAG, "<<<")));
        assert_eq!(out.classes(), &[DeliveryClass::Trailer]);
        assert_eq!(out.events()[0].0, Audience::Conn(7));
    }

    #[test]
    fn best_effort_error_is_styled_and_survives_every_disposition() {
        let mut out = Outbox::new();
        out.best_effort_error(ObjId(2), "runtime refusal");

        assert_eq!(out.classes(), &[DeliveryClass::BestEffort]);
        assert!(DeliveryClass::BestEffort.releases_on(DeliveryOutcome::NoWrite));
        assert!(DeliveryClass::BestEffort.releases_on(DeliveryOutcome::Committed));
        assert!(DeliveryClass::BestEffort.releases_on(DeliveryOutcome::Aborted));
        match &out.events()[0] {
            (Audience::Actor(actor), OutputEvent::Sys(text)) => {
                assert_eq!(*actor, ObjId(2));
                assert_eq!(text.to_plain_text(), "runtime refusal");
                assert_eq!(text.spans()[0].tag.as_deref(), Some("error"));
            }
            other => panic!("unexpected event: {other:?}"),
        }
    }

    #[test]
    fn failed_handler_checkpoint_keeps_only_abort_safe_suffix_in_order() {
        let mut out = Outbox::new();
        out.info(ObjId(1), "earlier");
        let checkpoint = out.len();
        out.info(ObjId(2), "speculative success");
        out.abort_info(ObjId(2), "first refusal");
        out.push_classified(
            DeliveryClass::BestEffort,
            Audience::Conn(9),
            OutputEvent::Sys(RichText::plain("transport status")),
        );
        out.error(ObjId(2), "second refusal");

        out.retain_abort_since(checkpoint);

        assert_eq!(
            out.classes(),
            &[
                DeliveryClass::OnCommit,
                DeliveryClass::OnAbort,
                DeliveryClass::BestEffort,
                DeliveryClass::OnAbort,
            ]
        );
        let text: Vec<_> = out
            .events()
            .iter()
            .map(|(_, event)| match event {
                OutputEvent::Sys(text) => text.to_plain_text(),
                other => panic!("unexpected event: {other:?}"),
            })
            .collect();
        assert_eq!(
            text,
            [
                "earlier",
                "first refusal",
                "transport status",
                "second refusal"
            ]
        );
    }

    #[test]
    fn name_span_tags_by_kind() {
        let (mut w, nick, hall) = setup();
        let exit = w.create(ObjKind::Exit, "north;n", GOD, Some(hall)).unwrap();
        let npc = w.create(ObjKind::Npc, "Barkeep", GOD, Some(hall)).unwrap();
        let thing = w.create(ObjKind::Thing, "mug", GOD, Some(hall)).unwrap();
        assert_eq!(name_span(&w, nick).tag.as_deref(), Some("player"));
        assert_eq!(name_span(&w, npc).tag.as_deref(), Some("npc"));
        assert_eq!(name_span(&w, hall).tag.as_deref(), Some("room"));
        assert_eq!(name_span(&w, thing).tag.as_deref(), Some("thing"));
        let e = name_span(&w, exit);
        assert_eq!(e.tag.as_deref(), Some("exit"));
        assert_eq!(e.text, "north"); // primary segment only
        assert_eq!(name_span(&w, ObjId(99)).text, "nothing");
        assert_eq!(obj_ref(&w, nick).id, nick.to_string());
    }

    #[test]
    fn room_view_basics_and_desc() {
        let reg = Registry::new();
        let (mut w, nick, hall) = setup();
        w.move_to(nick, hall).unwrap();
        w.set_attr(hall, "desc", Attr::text("A big hall.", GOD))
            .unwrap();
        let exit = w.create(ObjKind::Exit, "north;n", GOD, Some(hall)).unwrap();
        w.add_alias(exit, "no").unwrap();
        let ball = w.create(ObjKind::Thing, "ball", GOD, Some(hall)).unwrap();

        let rv = room_view(&reg, &w, nick, hall, DETACHED).unwrap();
        assert_eq!(rv.name, "Hall");
        assert_eq!(rv.id, hall.to_string());
        assert_eq!(rv.desc.to_plain_text(), "A big hall.");
        // Looker excluded; ball listed.
        assert_eq!(rv.contents.len(), 1);
        assert_eq!(rv.contents[0].name, "ball");
        assert_eq!(rv.contents[0].id, ball.to_string());
        // Exit name split into primary + aliases (segments then alias list).
        assert_eq!(rv.exits.len(), 1);
        assert_eq!(rv.exits[0].name, "north");
        assert_eq!(rv.exits[0].aliases, vec!["n".to_string(), "no".to_string()]);
        // Default desc when unset.
        let rv0 = room_view(&reg, &w, nick, LIMBO, DETACHED).unwrap();
        assert_eq!(rv0.desc.to_plain_text(), "You see nothing special.");
        assert!(room_view(&reg, &w, nick, ObjId(99), DETACHED).is_none());
    }

    #[test]
    fn exits_shown_leaves_out_the_going_and_the_dark() {
        let (mut w, nick, hall) = setup();
        let [open, dark, going] = ["north", "south", "east"]
            .map(|name| w.create(ObjKind::Exit, name, GOD, Some(hall)).unwrap());
        w.set_flag(dark, Flags::DARK, true).unwrap();
        w.set_flag(going, Flags::GOING, true).unwrap();
        assert_eq!(exits_shown(&w, nick, hall), [open]);
        // Whoever controls the dark one sees it, and whoever sees hidden things.
        assert_eq!(exits_shown(&w, GOD, hall), [open, dark]);
        w.get_mut(nick).unwrap().powers = Powers::SEE_HIDDEN;
        assert_eq!(exits_shown(&w, nick, hall), [open, dark]);
    }

    #[test]
    fn room_view_honors_dark_and_opaque() {
        let reg = Registry::new();
        let (mut w, nick, hall) = setup();
        w.move_to(nick, hall).unwrap();
        w.set_connected(nick, true); // a listed player must be connected (see below)
        let ball = w.create(ObjKind::Thing, "ball", GOD, Some(hall)).unwrap();
        let exit = w.create(ObjKind::Exit, "north", GOD, Some(hall)).unwrap();

        // DARK object hidden from plain players, visible to God (controls).
        // (Hall holds Nick and the ball; the looker is never listed.)
        w.set_flag(ball, Flags::DARK, true).unwrap();
        assert!(
            room_view(&reg, &w, nick, hall, DETACHED)
                .unwrap()
                .contents
                .is_empty()
        );
        assert_eq!(
            room_view(&reg, &w, GOD, hall, DETACHED)
                .unwrap()
                .contents
                .len(),
            2
        );
        w.set_flag(ball, Flags::DARK, false).unwrap();

        // DARK exit hidden.
        w.set_flag(exit, Flags::DARK, true).unwrap();
        assert!(
            room_view(&reg, &w, nick, hall, DETACHED)
                .unwrap()
                .exits
                .is_empty()
        );
        w.set_flag(exit, Flags::DARK, false).unwrap();

        // DARK room hides all contents from non-controllers.
        w.set_flag(hall, Flags::DARK, true).unwrap();
        assert!(
            room_view(&reg, &w, nick, hall, DETACHED)
                .unwrap()
                .contents
                .is_empty()
        );
        assert_eq!(
            room_view(&reg, &w, GOD, hall, DETACHED)
                .unwrap()
                .contents
                .len(),
            2
        );
        w.set_flag(hall, Flags::DARK, false).unwrap();

        // OPAQUE hides contents from outside lookers only.
        w.set_flag(hall, Flags::OPAQUE, true).unwrap();
        assert_eq!(
            room_view(&reg, &w, nick, hall, DETACHED)
                .unwrap()
                .contents
                .len(),
            1
        );
        let outsider = w.create(ObjKind::Player, "Out", GOD, Some(LIMBO)).unwrap();
        assert!(
            room_view(&reg, &w, outsider, hall, DETACHED)
                .unwrap()
                .contents
                .is_empty()
        );

        // SEE_HIDDEN power waives DARK (and OPAQUE-from-outside).
        w.set_flag(hall, Flags::DARK, true).unwrap();
        w.get_mut(outsider).unwrap().powers = Powers::SEE_HIDDEN;
        assert_eq!(
            room_view(&reg, &w, outsider, hall, DETACHED)
                .unwrap()
                .contents
                .len(),
            2
        );
    }

    #[test]
    fn room_view_hides_disconnected_players() {
        let reg = Registry::new();
        let (mut w, nick, hall) = setup();
        w.move_to(nick, hall).unwrap();
        w.set_connected(nick, true);
        let bob = w.create(ObjKind::Player, "Bob", GOD, Some(hall)).unwrap(); // offline
        let npc = w.create(ObjKind::Npc, "Barkeep", GOD, Some(hall)).unwrap();
        let mug = w.create(ObjKind::Thing, "mug", GOD, Some(hall)).unwrap();

        // Nick (connected) looks: sees the connected... nothing of self; the
        // NPC and the thing; NOT the offline Bob.
        let names: Vec<_> = room_view(&reg, &w, nick, hall, DETACHED)
            .unwrap()
            .contents
            .into_iter()
            .map(|r| r.name)
            .collect();
        assert!(names.contains(&"Barkeep".to_string()));
        assert!(names.contains(&"mug".to_string()));
        assert!(!names.contains(&"Bob".to_string()), "offline player hidden");

        // Not waived for staff/controllers either — God's look also hides Bob
        // (staff use `examine` to see who's offline in a room).
        let god_names: Vec<_> = room_view(&reg, &w, GOD, hall, DETACHED)
            .unwrap()
            .contents
            .into_iter()
            .map(|r| r.name)
            .collect();
        assert!(!god_names.contains(&"Bob".to_string()));
        assert!(god_names.contains(&"Nick".to_string())); // connected player shows

        // Bob reconnecting makes him appear.
        w.set_connected(bob, true);
        let names2: Vec<_> = room_view(&reg, &w, nick, hall, DETACHED)
            .unwrap()
            .contents
            .into_iter()
            .map(|r| r.name)
            .collect();
        assert!(names2.contains(&"Bob".to_string()));
        let _ = npc;
        let _ = mug;
    }

    #[test]
    fn room_view_includes_zone() {
        let reg = Registry::new();
        let (mut w, nick, hall) = setup();
        let zmo = w
            .create(ObjKind::Thing, "Downtown", GOD, Some(LIMBO))
            .unwrap();
        w.set_flag(zmo, Flags::ZONE_MASTER, true).unwrap();
        w.set_zone(hall, Some(zmo)).unwrap();
        let rv = room_view(&reg, &w, nick, hall, DETACHED).unwrap();
        assert_eq!(rv.zone.unwrap().name, "Downtown");
    }
}
