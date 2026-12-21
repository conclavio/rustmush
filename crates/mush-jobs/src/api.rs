//! The public, module-facing API: payload handlers and programmatic job
//! opening.
//!
//! # The payload-handler pattern
//!
//! The jobs module owns a registry of **payload handlers** living in a
//! typed module state slot ([`JobsApi`]) on the
//! [`World`]. Because state slots are keyed by `TypeId`
//! and `JobsApi` is exported, any other module can reach the registry
//! through the module API alone — no direct dependency on the jobs
//! module's internals, no second registry:
//!
//! 1. The jobs module declares the slot at registration
//!    (`reg.state(JobsApi::default())`), so it exists on the world from
//!    engine construction.
//! 2. A producing module (e.g. the WoD ruleset in M6) calls
//!    [`register_payload_handler`] — typically from its own
//!    `on_world_loaded`, which receives a full
//!    [`ModuleCtx`](mush_core::ModuleCtx) whose `ctx.w` is the world.
//! 3. The same module opens jobs carrying a [`JobPayload`] via
//!    [`open_job`] (e.g. `+xp/spend` files a job in its `xp` queue with
//!    the sheet diff as `data`).
//! 4. When staff run `+job/approve`, the jobs module looks the handler up
//!    by name and invokes it **before** flipping the status: the handler's
//!    world mutations, its queued persistence ops, and the job's own
//!    status write all ride the same command — one `WriteBatch`, one
//!    atomic commit. A handler error leaves the job untouched and is
//!    reported to the approver — and dispatch **discards every
//!    persistence op the failed command deferred** (the queue is
//!    truncated back on `Err`), so a handler that queued `ctx.persist`
//!    writes before failing never half-commits them.
//!
//! Handlers must still validate-then-apply for **world mutations**: RAM
//! changes made before an `Err` are not rolled back — only the deferred
//! persistence/timer/effect queue is.

use std::collections::HashMap;
use std::fmt;
use std::sync::Arc;

use mush_core::{Ctx, ModuleOp, ModuleWrite, ObjId, Registry, World};
use smol_str::SmolStr;

use crate::data::{
    Job, JobComment, JobPayload, JobStatus, JobsState, MAX_JOB_TITLE_BYTES, META_KEY, NS, Note,
    canon_category, job_key, meta_value, validate_comment_text, validate_ordinary_comment,
};

/// A registered payload applier. Invoked by `+job/approve` with the full
/// command [`Ctx`] (world, outbox, registry — the approving staffer is
/// `ctx.actor`) and the job being approved. `Err(reason)` aborts the
/// approval: the job keeps its status and the reason is shown to the
/// approver.
pub type PayloadHandlerFn = Arc<dyn Fn(&mut Ctx<'_>, &Job) -> Result<(), String> + Send + Sync>;

/// A registered status observer (S3): invoked after a job's status changes by
/// `+job/approve`, `+job/deny` or `+job/status`, with the job as it now stands
/// and the status it had. It rides the same command and write batch as the
/// change; it cannot refuse it.
pub type StatusObserverFn = Arc<dyn Fn(&mut Ctx<'_>, &Job, JobStatus) + Send + Sync>;

/// The exported handle other modules use to plug into job approval — a
/// payload-handler registry living in a module state slot on the world
/// (see the module docs for the pattern) — and, since S3, the status observers
/// a producing module registers to learn of a deny or a reopen.
#[derive(Clone, Default)]
pub struct JobsApi {
    pub(crate) handlers: HashMap<SmolStr, PayloadHandlerFn>,
    pub(crate) observers: Vec<(SmolStr, StatusObserverFn)>,
}

impl fmt::Debug for JobsApi {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let mut names: Vec<&str> = self.handlers.keys().map(SmolStr::as_str).collect();
        names.sort_unstable();
        write!(f, "JobsApi(handlers: {names:?})")
    }
}

/// Register a payload handler under `name`. Call this after the engine is
/// constructed with the jobs module loaded — typically from your module's
/// `on_world_loaded` (`ctx.w` is the world). Duplicate names and a world
/// without the jobs module are errors.
pub fn register_payload_handler(
    w: &mut World,
    name: &str,
    handler: PayloadHandlerFn,
) -> Result<(), String> {
    let api = w
        .module_state_mut::<JobsApi>()
        .ok_or_else(|| "the jobs module is not loaded".to_string())?;
    let key = SmolStr::new(name);
    if api.handlers.contains_key(&key) {
        return Err(format!("payload handler {name:?} is already registered"));
    }
    api.handlers.insert(key, handler);
    Ok(())
}

/// Register a status observer under `name` (S3). Call it as you would
/// [`register_payload_handler`]; a duplicate name and a world without the jobs
/// module are errors.
pub fn register_status_observer(
    w: &mut World,
    name: &str,
    observer: StatusObserverFn,
) -> Result<(), String> {
    let api = w
        .module_state_mut::<JobsApi>()
        .ok_or_else(|| "the jobs module is not loaded".to_string())?;
    if api.observers.iter().any(|(n, _)| n.as_str() == name) {
        return Err(format!("status observer {name:?} is already registered"));
    }
    api.observers.push((SmolStr::new(name), observer));
    Ok(())
}

/// Tell every registered observer that `job` moved from `previous`.
pub(crate) fn notify_status(ctx: &mut Ctx<'_>, job: &Job, previous: JobStatus) {
    let observers: Vec<StatusObserverFn> = ctx
        .state::<JobsApi>()
        .map(|api| api.observers.iter().map(|(_, o)| Arc::clone(o)).collect())
        .unwrap_or_default();
    for observer in observers {
        observer(ctx, job, previous);
    }
}

/// Everything needed to open a job programmatically.
#[derive(Clone, Debug)]
pub struct OpenJob {
    /// The registered queue to file it in (matched case-insensitively).
    pub queue: SmolStr,
    /// One-line title (must be non-empty).
    pub title: String,
    /// The opener (gets Sys notices on status changes and comments).
    pub opener: ObjId,
    /// Optional opening text, recorded as the first comment.
    pub text: Option<String>,
    /// Optional structured payload for `+job/approve` to apply.
    pub payload: Option<JobPayload>,
    /// Free-form tags.
    pub tags: Vec<SmolStr>,
}

/// Open a job: allocate the next sequential id, insert it, and queue the
/// write-through persistence ops (`job:{id}` plus the id-counter `meta`
/// doc) on `ctx`. This is what `+request` uses and what producing modules
/// call from their own commands. Returns the new job id.
pub fn open_job(ctx: &mut Ctx<'_>, spec: OpenJob) -> Result<u64, String> {
    let queue = queue_spec(ctx.reg, &spec.queue)
        .ok_or_else(|| format!("no such job queue: {}", spec.queue))?
        .name
        .clone();
    let title = spec.title.trim().to_string();
    if title.is_empty() {
        return Err("a job needs a title".to_string());
    }
    if title.len() > MAX_JOB_TITLE_BYTES {
        return Err(format!(
            "a job title may contain at most {MAX_JOB_TITLE_BYTES} UTF-8 bytes"
        ));
    }
    let opening_text = spec
        .text
        .as_deref()
        .map(str::trim)
        .filter(|text| !text.is_empty());
    if let Some(text) = opening_text {
        validate_comment_text(text)?;
    }
    let now = ctx.w.now();
    let st = ctx
        .w
        .module_state_mut::<JobsState>()
        .ok_or_else(|| "the jobs module is not loaded".to_string())?;
    let id = st
        .alloc_id()
        .ok_or_else(|| "the job id space is exhausted".to_string())?;
    let mut comments = Vec::new();
    if let Some(text) = opening_text {
        comments.push(JobComment {
            who: spec.opener,
            ts: now,
            text: text.to_string(),
        });
    }
    let job = Job {
        id,
        queue,
        title,
        opener: spec.opener,
        assignee: None,
        status: JobStatus::Open,
        tags: spec.tags,
        comments,
        payload: spec.payload,
        payload_applied: None,
        opened_at: now,
        updated_at: now,
    };
    let doc = job_doc(&job);
    let next_id = st.next_id;
    st.jobs.insert(id, job);
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: job_key(id),
            value: doc,
        },
    });
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: META_KEY.into(),
            value: meta_value(next_id),
        },
    });
    Ok(id)
}

/// Read one job (any caller; enforce visibility yourself if it matters).
#[must_use]
pub fn get_job(w: &World, id: u64) -> Option<&Job> {
    w.module_state::<JobsState>()?.jobs.get(&id)
}

/// Append a comment to an existing job programmatically (RAM + write-through),
/// the way a producing module attaches structured output to a ticket — the
/// WoD `+roll /job <n>` switch pins a roll's summary to job `id`. Updates the
/// in-RAM `JobsState` and queues the job-doc `JsonSet` on `ctx` so the store
/// and the read cache never diverge. Enforce visibility/permission at the call
/// site; this is the low-level primitive. Returns the job's title on success.
///
/// # Errors
///
/// Errors if the jobs module is not loaded, no job has that id, the job is
/// already closed (terminal), or the comment exceeds its byte/count limits.
pub fn add_comment(ctx: &mut Ctx<'_>, id: u64, who: ObjId, text: &str) -> Result<String, String> {
    let now = ctx.w.now();
    let st = ctx
        .w
        .module_state_mut::<JobsState>()
        .ok_or_else(|| "the jobs module is not loaded".to_string())?;
    let job = st
        .jobs
        .get_mut(&id)
        .ok_or_else(|| format!("no such job: {id}"))?;
    if job.status.is_terminal() {
        return Err(format!("job {id} is already closed"));
    }
    validate_ordinary_comment(job, text)?;
    job.comments.push(JobComment {
        who,
        ts: now,
        text: text.to_string(),
    });
    job.updated_at = now;
    let title = job.title.clone();
    let doc = job_doc(job);
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: job_key(id),
            value: doc,
        },
    });
    Ok(title)
}

/// Read one note by character and category (case-insensitive category).
///
/// Prefers the player-visible partition when both a public and a staff-only
/// note exist under the same category; use [`get_public_note`] or
/// [`get_staff_note`] to inspect a specific partition unambiguously.
#[must_use]
pub fn get_note<'w>(w: &'w World, owner: ObjId, category: &str) -> Option<&'w Note> {
    let st = w.module_state::<JobsState>()?;
    let cat = canon_category(category);
    st.notes
        .get(&(owner, false, cat.clone()))
        .or_else(|| st.notes.get(&(owner, true, cat)))
}

/// Read one player-visible note by character and category (case-insensitive).
#[must_use]
pub fn get_public_note<'w>(w: &'w World, owner: ObjId, category: &str) -> Option<&'w Note> {
    let st = w.module_state::<JobsState>()?;
    st.notes.get(&(owner, false, canon_category(category)))
}

/// Read one staff-only note by character and category (case-insensitive).
#[must_use]
pub fn get_staff_note<'w>(w: &'w World, owner: ObjId, category: &str) -> Option<&'w Note> {
    let st = w.module_state::<JobsState>()?;
    st.notes.get(&(owner, true, canon_category(category)))
}

/// Read all tickets opened by or assigned to `actor`, in sequential id order.
///
/// Enforces actor-only ticket visibility: never returns tickets opened by and
/// assigned to other actors, and never discloses staff-only queue entries that
/// `actor` does not own or hold assignment on.
#[must_use]
pub fn jobs_for_actor(w: &World, actor: ObjId, include_closed: bool) -> Vec<&Job> {
    let Some(st) = w.module_state::<JobsState>() else {
        return Vec::new();
    };
    st.jobs
        .values()
        .filter(|job| job.opener == actor || job.assignee == Some(actor))
        .filter(|job| include_closed || !job.status.is_terminal())
        .collect()
}

/// Read all player-visible (non-staff-only) notes on `owner`, in category order.
///
/// Staff-only notes are strictly excluded so callers can safely expose this
/// view to the character themselves.
#[must_use]
pub fn public_notes_for(w: &World, owner: ObjId) -> Vec<&Note> {
    let Some(st) = w.module_state::<JobsState>() else {
        return Vec::new();
    };
    st.notes
        .range((owner, false, SmolStr::default())..)
        .take_while(|((o, staff_only, _), _)| *o == owner && !*staff_only)
        .map(|(_, note)| note)
        .collect()
}

/// The registered queue spec for `name` (case-insensitive), if any.
#[must_use]
pub(crate) fn queue_spec<'r>(reg: &'r Registry, name: &str) -> Option<&'r mush_core::JobQueueSpec> {
    reg.job_queues()
        .iter()
        .find(|q| q.name.eq_ignore_ascii_case(name))
}

/// A job's persisted document form.
#[must_use]
pub(crate) fn job_doc(job: &Job) -> serde_json::Value {
    serde_json::to_value(job).expect("Job serializes")
}

/// A note's persisted document form.
#[must_use]
pub(crate) fn note_doc(note: &Note) -> serde_json::Value {
    serde_json::to_value(note).expect("Note serializes")
}

/// Why [`resolve_plain_job`] / [`deny_plain_job`] refused (look-back fold, D-LBK-6).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum PlainJobError {
    /// The jobs module is not loaded.
    NoJobs,
    /// No job has that id.
    NoSuchJob(u64),
    /// The job carries a payload. A payload is applied by `+job/approve` under a
    /// staffer's authority and nothing else may flip such a job to `Resolved`: that
    /// is the exact class E4c closed when it made `jobs.resolved` a fact answered
    /// from the applied-payload marker.
    PayloadNotPlain(u64),
    /// The job lives in a queue the caller does not own — producer identity is
    /// checked, never assumed.
    WrongQueue {
        /// The job.
        job: u64,
        /// The queue the caller named as its own.
        expected: SmolStr,
        /// The queue the job actually lives in.
        actual: SmolStr,
    },
    /// The job is already closed (`Resolved` or `Denied`); a retrying tick writes
    /// nothing.
    NotOpen {
        /// The job.
        job: u64,
        /// Where it stands.
        status: JobStatus,
    },
}

impl fmt::Display for PlainJobError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            PlainJobError::NoJobs => f.write_str("the jobs module is not loaded"),
            PlainJobError::NoSuchJob(id) => write!(f, "no such job: {id}"),
            PlainJobError::PayloadNotPlain(id) => write!(
                f,
                "job {id} carries a payload; only +job/approve, which runs it, may resolve it"
            ),
            PlainJobError::WrongQueue {
                job,
                expected,
                actual,
            } => write!(
                f,
                "job {job} lives in queue {actual:?}, not the caller's {expected:?}"
            ),
            PlainJobError::NotOpen { job, status } => write!(f, "job {job} is already {status}"),
        }
    }
}

impl std::error::Error for PlainJobError {}

/// **Resolve a plain (payload-less) job programmatically**, on behalf of the module
/// that owns its queue (look-back fold, D-LBK-6) — RAM + write-through, exactly like
/// [`add_comment`].
///
/// The producing-module counterpart to [`open_job`]. `+job/approve` and `+job/deny`
/// are how a *person* closes a ticket; this is how the module that raised one closes
/// it when the thing it was raised about resolved itself. E5's housing is the first
/// caller: a story window opens a `tacsim-story` job asking an ST to decide an eviction,
/// and when the tenant's support comes back the question is simply gone — leaving the
/// job open would put an ST in front of a decision about a home that is fine.
///
/// Three refusals make it the **only** external terminal path and keep it narrow:
///
/// - a job that carries a **payload** is refused ([`PlainJobError::PayloadNotPlain`]).
///   A payload is applied by `+job/approve` under a staffer's authority, and a module
///   flipping such a job to `Resolved` without running it is precisely the shape E4c
///   closed when it made `jobs.resolved` a fact answered from the applied marker —
///   this path runs **no** payload handler and can therefore resolve nothing that has
///   one;
/// - a job from any queue but `queue`, the caller's own, is refused
///   ([`PlainJobError::WrongQueue`]) — "only the producer resolves" is checked, not
///   assumed;
/// - a job already closed is refused ([`PlainJobError::NotOpen`]), so a retrying tick
///   writes nothing.
///
/// `note` (when non-empty) is recorded as a closing comment attributed to `by`.
///
/// # Errors
///
/// [`PlainJobError`].
pub fn resolve_plain_job(
    ctx: &mut Ctx<'_>,
    id: u64,
    queue: &str,
    by: ObjId,
    note: &str,
) -> Result<(), PlainJobError> {
    close_plain_job(ctx, id, queue, by, JobStatus::Resolved, note)
}

/// **Deny (withdraw) a plain job programmatically** — [`resolve_plain_job`]'s other
/// terminal, under exactly the same three refusals.
///
/// # Errors
///
/// [`PlainJobError`].
pub fn deny_plain_job(
    ctx: &mut Ctx<'_>,
    id: u64,
    queue: &str,
    by: ObjId,
    note: &str,
) -> Result<(), PlainJobError> {
    close_plain_job(ctx, id, queue, by, JobStatus::Denied, note)
}

fn close_plain_job(
    ctx: &mut Ctx<'_>,
    id: u64,
    queue: &str,
    by: ObjId,
    status: JobStatus,
    note: &str,
) -> Result<(), PlainJobError> {
    {
        let st = ctx
            .w
            .module_state::<JobsState>()
            .ok_or(PlainJobError::NoJobs)?;
        let job = st.jobs.get(&id).ok_or(PlainJobError::NoSuchJob(id))?;
        if job.payload.is_some() {
            return Err(PlainJobError::PayloadNotPlain(id));
        }
        if !job.queue.eq_ignore_ascii_case(queue) {
            return Err(PlainJobError::WrongQueue {
                job: id,
                expected: SmolStr::new(queue),
                actual: job.queue.clone(),
            });
        }
        if job.status.is_terminal() {
            return Err(PlainJobError::NotOpen {
                job: id,
                status: job.status,
            });
        }
    }
    set_job_status(ctx, id, by, status, note).map_err(|_| PlainJobError::NoSuchJob(id))
}

/// Close (or reopen) a job — RAM + write-through, exactly like [`add_comment`].
///
/// **Crate-private since the look-back fold (D-LBK-6).** It takes any [`JobStatus`]
/// and runs no payload handler, so as a public surface it let a module flip a
/// payload-bearing job to `Resolved` without applying its payload. The external
/// terminal path is [`resolve_plain_job`] / [`deny_plain_job`], which refuse a
/// payload, check the queue, and refuse a closed job; `+job/approve|deny` keep the
/// internal path where payload handlers run.
///
/// # Errors
///
/// Errors if the jobs module is not loaded, no job has that id, or the job is
/// already in that status (so a retrying tick writes nothing).
pub(crate) fn set_job_status(
    ctx: &mut Ctx<'_>,
    id: u64,
    by: ObjId,
    status: JobStatus,
    note: &str,
) -> Result<(), String> {
    let now = ctx.w.now();
    let st = ctx
        .w
        .module_state_mut::<JobsState>()
        .ok_or_else(|| "the jobs module is not loaded".to_string())?;
    let job = st
        .jobs
        .get_mut(&id)
        .ok_or_else(|| format!("no such job: {id}"))?;
    if job.status == status {
        return Err(format!("job {id} is already {status}"));
    }
    let note = note.trim();
    if !note.is_empty() {
        job.comments.push(JobComment {
            who: by,
            ts: now,
            text: note.to_string(),
        });
    }
    job.status = status;
    job.updated_at = now;
    let doc = job_doc(job);
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: job_key(id),
            value: doc,
        },
    });
    Ok(())
}
