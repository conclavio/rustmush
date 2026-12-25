//! The `+request` / `+jobs` / `+job` / `+note` / `+notes` command surface.
//!
//! Role gating, MUSH voice:
//!
//! - Working a queue (assign/approve/deny/status, seeing its full listing)
//!   requires the queue's registered `min_role`; a job's opener and
//!   assignee always see (and may comment on) their own jobs.
//! - Notes staff is Royalty+; players may write non-staff-only notes on
//!   their own character.
//! - The opener gets a Sys notice (tag `"jobs"`) on status changes and
//!   comments while connected.

use std::sync::Arc;

use mush_core::output::display_name;
use mush_core::{
    ArgShape, CmdError, CommandSpec, Ctx, ModError, ModuleOp, ModuleWrite, ObjId, ObjKind,
    Registrar, Registry, Role, World, match_object, obj_ref, perm,
};
use mush_proto::{ObjRef, OutputEvent, PLAYER_TEXT_TAG, RichText, Span};
use smol_str::SmolStr;

use crate::api::{JobsApi, OpenJob, add_comment, job_doc, note_doc, open_job, queue_spec};
use crate::data::{
    Approval, JOBS_LIST_PAGE_SIZE, Job, JobComment, JobStatus, JobsState, MAX_NOTES_PER_OBJECT,
    MAX_OPEN_REQUESTS_PER_PLAYER, NS, Note, REQ_QUEUE, fmt_ago, note_key, note_storage_key,
    staff_note_key, validate_note_category, validate_note_text, validate_terminal_comment,
};

/// Minimum role treated as "staff" for character notes.
pub const NOTES_STAFF: Role = Role::Royalty;

/// Register the whole command surface on the module's registrar.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.command(
        CommandSpec {
            name: "+request".into(),
            shape: ArgShape::EqPair,
            help: "+request <title>=<text> -- file a request with staff. It becomes a job \
                   in the REQ queue; you'll get a notice when its status changes. See your \
                   open requests with +jobs."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_request),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: "+jobs".into(),
            shape: ArgShape::Raw,
            help: "+jobs [<queue>] [<page>] -- list jobs you can see (paginated), optionally in \
                   one queue. Staff see every job in queues their role can work; everyone always \
                   sees jobs they opened or are assigned to."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_jobs),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: "+job".into(),
            shape: ArgShape::EqPair,
            switches: vec![
                "comment".into(),
                "assign".into(),
                "approve".into(),
                "deny".into(),
                "status".into(),
            ],
            help: "+job <#> -- show one job with its comment trail.\n\
                   +job/comment <#>=<text> -- add a comment (opener, assignee, or queue staff).\n\
                   +job/assign <#>=<staffer> -- assign a job (queue staff; an Open job \
                   becomes In progress).\n\
                   +job/approve <#>[=<comment>] -- resolve a job; a structured payload's \
                   registered handler is applied first and a handler failure leaves the \
                   job unchanged.\n\
                   +job/deny <#>=<reason> -- deny a job with a reason.\n\
                   +job/status <#>=<open|inprogress|resolved|denied> -- set the status \
                   directly (queue staff; never runs payload handlers -- use /approve \
                   for that; a terminal payload job cannot be reopened).\n\
                   The opener is notified of comments and status changes while connected."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_job),
    )?;
    reg.command(
        CommandSpec {
            name: "+note".into(),
            shape: ArgShape::EqPair,
            switches: vec!["approve".into(), "staff".into(), "public".into()],
            help: "+note <char> -- list a character's notes you may see.\n\
                   +note <char>/<category> -- read one note.\n\
                   +note <char>/<category>=<text> -- write a note (staff on anyone; \
                   players on their own character). Editing clears any approval stamp \
                   and keeps any staff-only mark.\n\
                   +note <char>/<category>= -- delete the note.\n\
                   +note/staff <char>/<category>=<text> -- staff: write a staff-only \
                   note, hidden from the character.\n\
                   +note/public <char>/<category>=<text> -- staff: rewrite a note \
                   without the staff-only mark, so the character can see it.\n\
                   +note/approve <char>/<category> -- staff: stamp a note approved."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_note),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: "+notes".into(),
            shape: ArgShape::None,
            help: "+notes -- list your own character's notes (staff-only notes stay \
                   hidden unless you are staff)."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_notes),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    Ok(())
}

// ----------------------------------------------------------------------
// Shared helpers
// ----------------------------------------------------------------------

/// The role needed to work `queue`. Unregistered queues (a producing
/// module not loaded this boot) fall back to Wizard.
fn queue_min_role(reg: &Registry, queue: &str) -> Role {
    queue_spec(reg, queue).map_or(Role::Wizard, |q| q.min_role)
}

/// Whether `who` can work `queue` (staff operations + full listing).
fn works_queue(w: &World, reg: &Registry, who: ObjId, queue: &str) -> bool {
    perm::has_role(w, who, queue_min_role(reg, queue))
}

/// Whether `who` may see `job`: opener and assignee always; otherwise
/// queue staff.
fn may_view_job(w: &World, reg: &Registry, who: ObjId, job: &Job) -> bool {
    job.opener == who || job.assignee == Some(who) || works_queue(w, reg, who, &job.queue)
}

/// Whether `who` is notes staff.
fn is_notes_staff(w: &World, who: ObjId) -> bool {
    perm::has_role(w, who, NOTES_STAFF)
}

/// Whether `who` may see `note`.
fn may_see_note(w: &World, who: ObjId, note: &Note) -> bool {
    is_notes_staff(w, who) || (note.owner == who && !note.staff_only)
}

/// Parse the job id from the command's lhs.
fn parse_job_id(lhs: &str) -> Result<u64, CmdError> {
    let s = lhs.trim().trim_start_matches('#');
    if s.is_empty() {
        return Err(CmdError::msg("Which job? (+job <#>)"));
    }
    s.parse::<u64>()
        .map_err(|_| CmdError::msg(format!("\"{s}\" is not a job number.")))
}

/// A clone of the job, or "No such job.".
fn job_clone(ctx: &Ctx<'_>, id: u64) -> Result<Job, CmdError> {
    ctx.w
        .module_state::<JobsState>()
        .and_then(|st| st.jobs.get(&id))
        .cloned()
        .ok_or_else(|| CmdError::msg("No such job."))
}

/// Resolve a character (player or NPC) by name, `*name`, `#dbref`, or
/// `me`, globally.
fn resolve_char(w: &World, looker: ObjId, name: &str) -> Result<ObjId, CmdError> {
    let name = name.trim();
    let id = w
        .resolve_player(name)
        .or_else(|| match_object(w, looker, name).ok())
        .ok_or_else(|| CmdError::msg(format!("No such character: {name}.")))?;
    match w.get(id).map(|o| o.kind) {
        Some(ObjKind::Player | ObjKind::Npc) => Ok(id),
        _ => Err(CmdError::msg(format!("{name} is not a character."))),
    }
}

/// Mutate job `id` in place, persist the whole document, and return a
/// clone of the updated job. `updated_at` is stamped automatically.
fn update_job(ctx: &mut Ctx<'_>, id: u64, mutate: impl FnOnce(&mut Job)) -> Result<Job, CmdError> {
    let now = ctx.w.now();
    let st = ctx
        .w
        .module_state_mut::<JobsState>()
        .ok_or_else(|| CmdError::msg("The jobs module is not loaded."))?;
    let job = st
        .jobs
        .get_mut(&id)
        .ok_or_else(|| CmdError::msg("No such job."))?;
    mutate(job);
    job.updated_at = now;
    let doc = job_doc(job);
    let updated = job.clone();
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: crate::data::job_key(id),
            value: doc,
        },
    });
    Ok(updated)
}

/// Notify the opener of job `id` (tag `"jobs"`) if they are connected and
/// not the acting player.
fn notify_opener(ctx: &mut Ctx<'_>, opener: ObjId, id: u64, msg: RichText) {
    notify(ctx, opener, id, msg);
}

/// Notify any actor about job `id` (tag `"jobs"`) if connected and not the
/// actor: the classic Sys line for the scrollback, and — interface plan I11,
/// the producer §3.11 promised and look-back I11-C24 found missing — a
/// `Notice` in the `jobs` category whose one action prefills `+job <id>`, so
/// the web tray and the TUI's unseen count carry it and a tap opens the job.
/// `msg` marks the title and any comment as their writers' words.
fn notify(ctx: &mut Ctx<'_>, who: ObjId, id: u64, msg: RichText) {
    if who != ctx.actor && ctx.w.is_connected(who) {
        // On that surface only the marks of a person's words are kept.
        let plain: RichText = msg
            .spans()
            .iter()
            .map(|span| match span.tag.as_deref() {
                Some(PLAYER_TEXT_TAG) => span.clone(),
                _ => Span::plain(&span.text),
            })
            .collect();
        ctx.out.to_actor(who, OutputEvent::Sys(msg));
        ctx.notice_info(who, "jobs", plain, Some(("Open", &format!("+job {id}"))));
    }
}

// ----------------------------------------------------------------------
// +request / +jobs / +job
// ----------------------------------------------------------------------

fn cmd_request(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let title = ctx.args.lhs().trim().to_string();
    let text = ctx
        .args
        .rhs()
        .map(str::trim)
        .unwrap_or_default()
        .to_string();
    if title.is_empty() || text.is_empty() {
        return Err(CmdError::msg("Usage: +request <title>=<text>"));
    }
    if !works_queue(ctx.w, ctx.reg, ctx.actor, REQ_QUEUE) {
        let open = ctx
            .w
            .module_state::<JobsState>()
            .map_or(0, |st| st.open_request_count(ctx.actor));
        if open >= MAX_OPEN_REQUESTS_PER_PLAYER {
            return Err(CmdError::msg(format!(
                "You already have {open} open requests (the cap is \
                 {MAX_OPEN_REQUESTS_PER_PLAYER}). Wait for staff to resolve some first."
            )));
        }
    }
    let id = open_job(
        ctx,
        OpenJob {
            queue: REQ_QUEUE.into(),
            title: title.clone(),
            opener: ctx.actor,
            text: Some(text),
            payload: None,
            tags: Vec::new(),
        },
    )
    .map_err(CmdError::msg)?;
    ctx.out.info(
        ctx.actor,
        format!("Request filed as job {id} in queue {REQ_QUEUE}. Track it with +job {id}."),
    );
    // Interface programme D5: staff hear about a new request on their relay
    // sink too (the Discord staff channel, when the operator mapped one). The
    // title is the player's own words, the same staff read in `+jobs`.
    let opener = display_name(ctx.w, ctx.actor);
    let now_ms = ctx.w.now().saturating_mul(1000);
    ctx.out.push(
        mush_core::Audience::Relay(mush_proto::SmolStr::new(
            mush_core::output::STAFF_RELAY_SINK,
        )),
        mush_proto::OutputEvent::Notice {
            id: 0,
            severity: mush_proto::NoticeSeverity::Info,
            category: mush_proto::SmolStr::new("request"),
            text: RichText::plain(format!("+request #{id} from {opener}: "))
                .span(Span::player_text(&title, Some(obj_ref(ctx.w, ctx.actor)))),
            action: Some(mush_proto::NoticeAction {
                label: "Open".into(),
                prefill: format!("+job {id}"),
            }),
            ts: now_ms,
        },
    );
    Ok(())
}

fn parse_page_token(tok: &str) -> Result<Option<usize>, CmdError> {
    let raw = tok
        .strip_prefix("page=")
        .or_else(|| tok.strip_prefix("PAGE="));
    if let Some(num) = raw {
        let page = num
            .parse::<usize>()
            .ok()
            .filter(|n| *n >= 1)
            .ok_or_else(|| CmdError::msg("Page number must be a positive integer."))?;
        return Ok(Some(page));
    }
    if tok.chars().all(|c| c.is_ascii_digit()) && !tok.is_empty() {
        let page = tok
            .parse::<usize>()
            .ok()
            .filter(|n| *n >= 1)
            .ok_or_else(|| CmdError::msg("Page number must be a positive integer."))?;
        return Ok(Some(page));
    }
    Ok(None)
}

fn cmd_jobs(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let tokens: Vec<&str> = raw.split_whitespace().collect();
    if tokens.len() > 2 {
        return Err(CmdError::msg("Usage: +jobs [<queue>] [<page>]"));
    }
    let mut filter: Option<SmolStr> = None;
    let mut page: usize = 1;
    let mut page_set = false;
    for tok in tokens {
        if filter.is_none()
            && !page_set
            && let Some(q) = queue_spec(ctx.reg, tok)
        {
            filter = Some(q.name.clone());
            continue;
        }
        if !page_set && let Some(p) = parse_page_token(tok)? {
            page = p;
            page_set = true;
            continue;
        }
        if filter.is_none() {
            return Err(CmdError::msg(format!("No such job queue: {tok}.")));
        }
        return Err(CmdError::msg("Usage: +jobs [<queue>] [<page>]"));
    }
    let Some(st) = ctx.w.module_state::<JobsState>() else {
        return Err(CmdError::msg("The jobs module is not loaded."));
    };
    let visible: Vec<&Job> = st
        .jobs
        .values()
        .filter(|j| filter.as_ref().is_none_or(|f| j.queue == *f))
        .filter(|j| may_view_job(ctx.w, ctx.reg, ctx.actor, j))
        .collect();
    let total = visible.len();
    if total == 0 {
        ctx.out.info(ctx.actor, "No jobs to show.");
        return Ok(());
    }
    let total_pages = total.div_ceil(JOBS_LIST_PAGE_SIZE);
    if page > total_pages {
        ctx.out.info(
            ctx.actor,
            format!("No jobs on page {page} (pages 1-{total_pages}, {total} total)."),
        );
        return Ok(());
    }
    let start = page.saturating_sub(1).saturating_mul(JOBS_LIST_PAGE_SIZE);
    // Each row in three parts: the title is the opener's words, marked as such.
    let rows: Vec<(String, String, String, ObjRef)> = visible
        .into_iter()
        .skip(start)
        .take(JOBS_LIST_PAGE_SIZE)
        .map(|j| {
            let assignee = j
                .assignee
                .map_or_else(|| "-".to_string(), |a| display_name(ctx.w, a));
            (
                format!("{:>4}  {:<8} {:<12} ", j.id, j.queue, j.status),
                format!("{:<30}", j.title),
                format!(" {} / {}", display_name(ctx.w, j.opener), assignee),
                obj_ref(ctx.w, j.opener),
            )
        })
        .collect();
    let shown = rows.len();
    ctx.out.info(
        ctx.actor,
        format!(
            "{:>4}  {:<8} {:<12} {:<30} {}",
            "Job", "Queue", "Status", "Title", "Opener / Assignee"
        ),
    );
    for (before, title, after, opener) in rows {
        ctx.out
            .player_text_to_actor(ctx.actor, "system", &before, &title, &after, Some(opener));
    }
    if total > JOBS_LIST_PAGE_SIZE || page > 1 {
        let end = start.saturating_add(shown);
        let queue_prefix = filter
            .as_ref()
            .map_or_else(String::new, |q| format!("{q} "));
        ctx.out.info(
            ctx.actor,
            format!(
                "Showing {}-{end} of {total} jobs (page {page}/{total_pages}). Use +jobs {queue_prefix}<page> for more.",
                start + 1
            ),
        );
    }
    Ok(())
}

fn cmd_job(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let switches: Vec<String> = ctx.switches.iter().map(str::to_string).collect();
    if switches.len() > 1 {
        return Err(CmdError::msg("Pick one +job switch."));
    }
    match switches.first().map(String::as_str) {
        None => job_detail(ctx),
        Some("comment") => job_comment(ctx),
        Some("assign") => job_assign(ctx),
        Some("approve") => job_approve(ctx),
        Some("deny") => job_deny(ctx),
        Some("status") => job_status(ctx),
        Some(other) => Err(CmdError::msg(format!("Unknown +job switch /{other}."))),
    }
}

fn job_detail(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let job = job_clone(ctx, id)?;
    if !may_view_job(ctx.w, ctx.reg, ctx.actor, &job) {
        return Err(CmdError::msg("Permission denied."));
    }
    let now = ctx.w.now();
    let assignee = job
        .assignee
        .map_or_else(|| "(none)".to_string(), |a| display_name(ctx.w, a));
    ctx.out.player_text_to_actor(
        ctx.actor,
        "system",
        &format!("Job {} [{}] -- ", job.id, job.queue),
        &job.title,
        "",
        Some(obj_ref(ctx.w, job.opener)),
    );
    ctx.out.info(
        ctx.actor,
        format!(
            "Status: {}   Opener: {}   Assignee: {}",
            job.status,
            display_name(ctx.w, job.opener),
            assignee
        ),
    );
    ctx.out.info(
        ctx.actor,
        format!(
            "Opened: {} ago   Updated: {} ago",
            fmt_ago(now, job.opened_at),
            fmt_ago(now, job.updated_at)
        ),
    );
    if !job.tags.is_empty() {
        let tags: Vec<&str> = job.tags.iter().map(SmolStr::as_str).collect();
        ctx.out
            .info(ctx.actor, format!("Tags: {}", tags.join(", ")));
    }
    if let Some(p) = &job.payload {
        ctx.out.info(
            ctx.actor,
            format!("Payload: {} (applied on approval)", p.handler),
        );
    }
    if job.comments.is_empty() {
        ctx.out.info(ctx.actor, "No comments.");
    } else {
        ctx.out.info(ctx.actor, "Comments:");
        for (i, c) in job.comments.iter().enumerate() {
            let before = format!(
                "  {}. {} ({} ago): ",
                i + 1,
                display_name(ctx.w, c.who),
                fmt_ago(now, c.ts)
            );
            let author = Some(obj_ref(ctx.w, c.who));
            ctx.out
                .player_text_to_actor(ctx.actor, "system", &before, &c.text, "", author);
        }
    }
    Ok(())
}

fn job_comment(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let text = ctx
        .args
        .rhs()
        .map(str::trim)
        .unwrap_or_default()
        .to_string();
    if text.is_empty() {
        return Err(CmdError::msg("Usage: +job/comment <#>=<text>"));
    }
    let job = job_clone(ctx, id)?;
    if !may_view_job(ctx.w, ctx.reg, ctx.actor, &job) {
        return Err(CmdError::msg("Permission denied."));
    }
    let who = ctx.actor;
    add_comment(ctx, id, who, &text).map_err(CmdError::msg)?;
    ctx.out
        .info(ctx.actor, format!("Comment added to job {id}."));
    let who = display_name(ctx.w, ctx.actor);
    let before = format!("{who} commented on job {id} (");
    let msg = RichText::with_player_text("jobs", &before, &job.title, "): ", None)
        .span(Span::player_text(text, Some(obj_ref(ctx.w, ctx.actor))));
    notify_opener(ctx, job.opener, id, msg);
    Ok(())
}

fn job_assign(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let target = ctx
        .args
        .rhs()
        .map(str::trim)
        .unwrap_or_default()
        .to_string();
    if target.is_empty() {
        return Err(CmdError::msg("Usage: +job/assign <#>=<staffer>"));
    }
    let job = job_clone(ctx, id)?;
    if !works_queue(ctx.w, ctx.reg, ctx.actor, &job.queue) {
        return Err(CmdError::msg("Permission denied."));
    }
    let staffer = resolve_char(ctx.w, ctx.actor, &target)?;
    if !works_queue(ctx.w, ctx.reg, staffer, &job.queue) {
        return Err(CmdError::msg(format!(
            "{} cannot work queue {}.",
            display_name(ctx.w, staffer),
            job.queue
        )));
    }
    let job = update_job(ctx, id, move |j| {
        j.assignee = Some(staffer);
        if j.status == JobStatus::Open {
            j.status = JobStatus::InProgress;
        }
    })?;
    let staffer_name = display_name(ctx.w, staffer);
    ctx.out
        .info(ctx.actor, format!("Job {id} assigned to {staffer_name}."));
    let msg = RichText::with_player_text(
        "jobs",
        &format!("Job {id} ("),
        &job.title,
        &format!(") has been assigned to {staffer_name}."),
        None,
    );
    notify_opener(ctx, job.opener, id, msg);
    let before = format!("You have been assigned job {id} (");
    let msg = RichText::with_player_text("jobs", &before, &job.title, ").", None);
    notify(ctx, staffer, id, msg);
    Ok(())
}

fn job_approve(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let comment = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|t| !t.is_empty())
        .map(str::to_string);
    let job = job_clone(ctx, id)?;
    if !works_queue(ctx.w, ctx.reg, ctx.actor, &job.queue) {
        return Err(CmdError::msg("Permission denied."));
    }
    if job.status.is_terminal() {
        return Err(CmdError::msg(format!(
            "Job {id} is already {}.",
            job.status.to_string().to_lowercase()
        )));
    }
    if let Some(text) = &comment {
        validate_terminal_comment(&job, text).map_err(CmdError::msg)?;
    }
    // Apply the structured payload first: a missing handler or a handler
    // error aborts here, leaving the job untouched. On success the
    // handler's mutations and the status flip below commit atomically
    // (same command, same WriteBatch).
    if let Some(payload) = &job.payload {
        let handler = ctx
            .state::<JobsApi>()
            .and_then(|api| api.handlers.get(&payload.handler).cloned())
            .ok_or_else(|| {
                CmdError::msg(format!(
                    "No payload handler {:?} is registered; job {id} unchanged.",
                    payload.handler
                ))
            })?;
        handler(ctx, &job).map_err(|e| {
            CmdError::msg(format!(
                "Payload handler {:?} failed: {e} Job {id} unchanged.",
                payload.handler
            ))
        })?;
    }
    let (who, ts) = (ctx.actor, ctx.w.now());
    let stamp = comment.clone();
    let applied = job.payload.is_some();
    let previous = job.status;
    let job = update_job(ctx, id, move |j| {
        j.status = JobStatus::Resolved;
        // E4c verify fold, E3: the **applied marker**, written in the same command
        // and the same batch as the handler mutations above. It is what the
        // economy's `jobs.resolved` fact answers from: a status flip settles
        // nothing, because a status is not a fact about the past.
        if applied {
            j.payload_applied = Some(ts);
        }
        if let Some(text) = stamp {
            j.comments.push(JobComment { who, ts, text });
        }
    })?;
    crate::api::notify_status(ctx, &job, previous);
    // Approval is durability-critical (PLAN: XP approval gates its
    // confirmation on the store ack): "Job N approved." — and the payload
    // handler's applied effects — must not be confirmed before the batch
    // carrying them is acknowledged.
    ctx.gate_on_durable_ack();
    ctx.out.info(ctx.actor, format!("Job {id} approved."));
    let who = display_name(ctx.w, ctx.actor);
    let mut msg = RichText::with_player_text(
        "jobs",
        &format!("Your job {id} ("),
        &job.title,
        &format!(") has been approved by {who}."),
        None,
    );
    if let Some(text) = comment {
        let author = Some(obj_ref(ctx.w, ctx.actor));
        msg = msg.span(Span::player_text(format!(" {text}"), author));
    }
    notify_opener(ctx, job.opener, id, msg);
    Ok(())
}

fn job_deny(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let reason = ctx
        .args
        .rhs()
        .map(str::trim)
        .unwrap_or_default()
        .to_string();
    if reason.is_empty() {
        return Err(CmdError::msg("Usage: +job/deny <#>=<reason>"));
    }
    let job = job_clone(ctx, id)?;
    if !works_queue(ctx.w, ctx.reg, ctx.actor, &job.queue) {
        return Err(CmdError::msg("Permission denied."));
    }
    if job.status.is_terminal() {
        return Err(CmdError::msg(format!(
            "Job {id} is already {}.",
            job.status.to_string().to_lowercase()
        )));
    }
    validate_terminal_comment(&job, &reason).map_err(CmdError::msg)?;
    let (who, ts) = (ctx.actor, ctx.w.now());
    let reason_comment = reason.clone();
    let previous = job.status;
    let job = update_job(ctx, id, move |j| {
        j.status = JobStatus::Denied;
        j.comments.push(JobComment {
            who,
            ts,
            text: reason_comment,
        });
    })?;
    crate::api::notify_status(ctx, &job, previous);
    ctx.out.info(ctx.actor, format!("Job {id} denied."));
    let who = display_name(ctx.w, ctx.actor);
    let msg = RichText::with_player_text(
        "jobs",
        &format!("Your job {id} ("),
        &job.title,
        &format!(") has been denied by {who}: "),
        None,
    )
    .span(Span::player_text(reason, Some(obj_ref(ctx.w, ctx.actor))));
    notify_opener(ctx, job.opener, id, msg);
    Ok(())
}

fn job_status(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = parse_job_id(ctx.args.lhs())?;
    let wanted = ctx.args.rhs().map(str::trim).unwrap_or_default();
    let status = JobStatus::parse(wanted)
        .ok_or_else(|| CmdError::msg("Valid statuses: open, inprogress, resolved, denied."))?;
    let job = job_clone(ctx, id)?;
    if !works_queue(ctx.w, ctx.reg, ctx.actor, &job.queue) {
        return Err(CmdError::msg("Permission denied."));
    }
    // A payload job that reached a terminal status may have had its
    // payload APPLIED (approve) — reopening it would let a second
    // /approve run the handler again with no applied-marker to stop it
    // (double XP spend). Payload jobs are one-shot: once terminal, they
    // stay terminal.
    if job.payload.is_some() && job.status.is_terminal() && !status.is_terminal() {
        return Err(CmdError::msg(format!(
            "Job {id} is {} and carries a payload; payload jobs cannot be \
             reopened (file a new one).",
            job.status.to_string().to_lowercase()
        )));
    }
    // E4c verify fold, E3: **a payload job resolves only through `/approve`**, and
    // its `Resolved` is not a status staff can move off afterwards.
    //
    // `Resolved` on a payload job is what the economy's `jobs.resolved` fact is
    // about, so this command was a settlement lever: `+job/status <n>=resolved`
    // released escrow on a payload that had never run, and `Resolved` -> `Denied`
    // (terminal to terminal, so the reopen guard above let it through) took the
    // answer back after money had already moved on it.
    if job.payload.is_some() {
        if status == JobStatus::Resolved {
            return Err(CmdError::msg(format!(
                "Job {id} carries a payload: it is resolved by +job/approve, which runs the \
                 payload, and by nothing else."
            )));
        }
        if job.status == JobStatus::Resolved {
            return Err(CmdError::msg(format!(
                "Job {id} carries a payload and is resolved; that is a fact about what was \
                 applied and cannot be moved."
            )));
        }
    }
    let previous = job.status;
    let job = update_job(ctx, id, move |j| {
        j.status = status;
    })?;
    crate::api::notify_status(ctx, &job, previous);
    ctx.out
        .info(ctx.actor, format!("Job {id} status set to {status}."));
    let who = display_name(ctx.w, ctx.actor);
    let msg = RichText::with_player_text(
        "jobs",
        &format!("Job {id} ("),
        &job.title,
        &format!(") status changed to {status} by {who}."),
        None,
    );
    notify_opener(ctx, job.opener, id, msg);
    Ok(())
}

// ----------------------------------------------------------------------
// +note / +notes
// ----------------------------------------------------------------------

fn cmd_note(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let approve = ctx.switches.has("approve");
    let staff_mark = ctx.switches.has("staff");
    let public = ctx.switches.has("public");
    if usize::from(approve) + usize::from(staff_mark) + usize::from(public) > 1 {
        return Err(CmdError::msg("Pick one +note switch."));
    }
    let flag = match (staff_mark, public) {
        (true, _) => StaffFlag::Set,
        (_, true) => StaffFlag::Clear,
        _ => StaffFlag::Keep,
    };
    let lhs = ctx.args.lhs().to_string();
    let rhs = ctx.args.rhs().map(str::to_string);
    let (char_name, raw_category) = match lhs.split_once('/') {
        Some((c, cat)) => (c.trim().to_string(), Some(cat)),
        None => (lhs.trim().to_string(), None),
    };
    if char_name.is_empty() {
        return Err(CmdError::msg("Usage: +note <char>[/<category>][=<text>]"));
    }
    let staff = is_notes_staff(ctx.w, ctx.actor);
    // Gate staff-only switches and target resolution before inspecting other
    // objects, so non-staff players cannot probe dbrefs or character existence
    // via "No such character" vs "is not a character" vs "Permission denied".
    if !staff && (approve || staff_mark || public) {
        return Err(CmdError::msg("Permission denied."));
    }
    let who = if staff {
        resolve_char(ctx.w, ctx.actor, &char_name)?
    } else {
        match resolve_char(ctx.w, ctx.actor, &char_name) {
            Ok(id) if id == ctx.actor => id,
            _ => return Err(CmdError::msg("Permission denied.")),
        }
    };
    let category = match raw_category {
        Some(cat) => Some(validate_note_category(cat).map_err(CmdError::msg)?),
        None => None,
    };

    if approve {
        return note_approve(ctx, who, category, rhs);
    }
    if let Some(text) = rhs {
        let Some(cat) = category else {
            return Err(CmdError::msg("Usage: +note <char>/<category>=<text>"));
        };
        return note_write(ctx, who, cat, text.trim().to_string(), flag);
    }
    if staff_mark {
        return Err(CmdError::msg("Usage: +note/staff <char>/<category>=<text>"));
    }
    if public {
        return Err(CmdError::msg(
            "Usage: +note/public <char>/<category>=<text>",
        ));
    }
    match category {
        Some(cat) => note_read(ctx, who, &cat),
        None => note_list(ctx, who),
    }
}

fn note_approve(
    ctx: &mut Ctx<'_>,
    who: ObjId,
    category: Option<SmolStr>,
    rhs: Option<String>,
) -> Result<(), CmdError> {
    if !is_notes_staff(ctx.w, ctx.actor) {
        return Err(CmdError::msg("Permission denied."));
    }
    let Some(cat) = category else {
        return Err(CmdError::msg("Usage: +note/approve <char>/<category>"));
    };
    if rhs.is_some() {
        return Err(CmdError::msg("+note/approve takes no text."));
    }
    let (by, at) = (ctx.actor, ctx.w.now());
    let (doc, is_staff_only, cleanup_legacy) = {
        let st = ctx
            .w
            .module_state_mut::<JobsState>()
            .ok_or_else(|| CmdError::msg("The jobs module is not loaded."))?;
        let is_staff_only = if st.notes.contains_key(&(who, false, cat.clone())) {
            false
        } else if st.notes.contains_key(&(who, true, cat.clone())) {
            true
        } else {
            return Err(CmdError::msg("No such note."));
        };
        let note = st
            .notes
            .get_mut(&(who, is_staff_only, cat.clone()))
            .ok_or_else(|| CmdError::msg("No such note."))?;
        if note.approved.is_some() {
            return Err(CmdError::msg("That note is already approved."));
        }
        note.approved = Some(Approval { by, at });
        let doc = note_doc(note);
        let cleanup_legacy = is_staff_only
            && st.legacy_staff_notes.remove(&(who, cat.clone()))
            && !st.notes.contains_key(&(who, false, cat.clone()));
        (doc, is_staff_only, cleanup_legacy)
    };
    ctx.persist(ModuleOp {
        ns: NS.into(),
        op: ModuleWrite::JsonSet {
            key: note_storage_key(who, is_staff_only, &cat),
            value: doc,
        },
    });
    if cleanup_legacy {
        ctx.persist(ModuleOp {
            ns: NS.into(),
            op: ModuleWrite::Del {
                key: note_key(who, &cat),
            },
        });
    }
    ctx.out.info(
        ctx.actor,
        format!("Note '{cat}' on {} approved.", display_name(ctx.w, who)),
    );
    Ok(())
}

/// What a `+note` write does to the stored staff-only mark.
#[derive(Clone, Copy, PartialEq, Eq)]
enum StaffFlag {
    /// Plain `+note`: carry any existing mark forward, so a staff edit without
    /// `/staff` cannot silently expose a staff-only note to its subject.
    Keep,
    /// `+note/staff`: mark the note staff-only.
    Set,
    /// `+note/public`: clear the mark (staff only).
    Clear,
}

/// Which of the notes `cat` on `who` a write or a deletion is for: true for the staff-only one.
/// `staff` says whether the writer is.
fn written_note(
    st: &JobsState,
    staff: bool,
    who: ObjId,
    target_name: &str,
    cat: &SmolStr,
    flag: StaffFlag,
) -> Result<bool, String> {
    if !staff {
        // Strictly the public partition, so that private moderator notes can
        // neither be deleted nor inferred (EXT-P3-1).
        return Ok(false);
    }
    let there = |staff_only| st.notes.contains_key(&(who, staff_only, cat.clone()));
    match flag {
        StaffFlag::Set => Ok(true),
        StaffFlag::Clear => Ok(false),
        StaffFlag::Keep if there(false) && there(true) => Err(format!(
            "Both a public and a staff-only '{cat}' note exist on {target_name}; use \
             +note/public or +note/staff."
        )),
        StaffFlag::Keep => Ok(there(true)),
    }
}

fn note_write(
    ctx: &mut Ctx<'_>,
    who: ObjId,
    cat: SmolStr,
    text: String,
    flag: StaffFlag,
) -> Result<(), CmdError> {
    let staff = is_notes_staff(ctx.w, ctx.actor);
    if !staff && (flag != StaffFlag::Keep || who != ctx.actor) {
        return Err(CmdError::msg("Permission denied."));
    }
    let author = ctx.actor;
    let target_name = display_name(ctx.w, who);
    let mut ops: Vec<ModuleWrite> = Vec::new();
    let deleted = text.is_empty();
    {
        let st = ctx
            .w
            .module_state_mut::<JobsState>()
            .ok_or_else(|| CmdError::msg("The jobs module is not loaded."))?;
        let target = written_note(st, staff, who, &target_name, &cat, flag).map_err(CmdError::msg);

        if deleted {
            // Deletion: `+note <char>/<category>=` (or `/staff` / `/public` for staff).
            let target_staff_only = target?;
            if st
                .notes
                .remove(&(who, target_staff_only, cat.clone()))
                .is_none()
            {
                return Err(CmdError::msg("No such note."));
            }
            ops.push(ModuleWrite::Del {
                key: note_storage_key(who, target_staff_only, &cat),
            });
            if target_staff_only
                && st.legacy_staff_notes.remove(&(who, cat.clone()))
                && !st.notes.contains_key(&(who, false, cat.clone()))
            {
                ops.push(ModuleWrite::Del {
                    key: note_key(who, &cat),
                });
            }
        } else {
            validate_note_text(&text).map_err(CmdError::msg)?;
            let target_staff_only = target?;
            let is_new = !st
                .notes
                .contains_key(&(who, target_staff_only, cat.clone()));
            if is_new && st.note_count_by_visibility(who, target_staff_only) >= MAX_NOTES_PER_OBJECT
            {
                return Err(CmdError::msg(format!(
                    "{target_name} already has the maximum of {MAX_NOTES_PER_OBJECT} notes."
                )));
            }
            // If a legacy staff-only note still resides at `note:{who}:{cat}`
            // and a public note is being written to that same category (without
            // `/public` clearing it), migrate the staff note to `staff_note:`
            // before overwriting `note:{who}:{cat}` so it is never lost.
            if !target_staff_only
                && flag != StaffFlag::Clear
                && st.legacy_staff_notes.remove(&(who, cat.clone()))
                && let Some(staff_note) = st.notes.get(&(who, true, cat.clone()))
            {
                ops.push(ModuleWrite::JsonSet {
                    key: staff_note_key(who, &cat),
                    value: note_doc(staff_note),
                });
            }
            let note = Note {
                owner: who,
                category: cat.clone(),
                text,
                author,
                staff_only: target_staff_only,
                approved: None,
            };
            let doc = note_doc(&note);
            st.notes.insert((who, target_staff_only, cat.clone()), note);
            ops.push(ModuleWrite::JsonSet {
                key: note_storage_key(who, target_staff_only, &cat),
                value: doc,
            });
            if flag == StaffFlag::Clear {
                if st.notes.remove(&(who, true, cat.clone())).is_some() {
                    ops.push(ModuleWrite::Del {
                        key: staff_note_key(who, &cat),
                    });
                }
                st.legacy_staff_notes.remove(&(who, cat.clone()));
            } else if target_staff_only
                && st.legacy_staff_notes.remove(&(who, cat.clone()))
                && !st.notes.contains_key(&(who, false, cat.clone()))
            {
                ops.push(ModuleWrite::Del {
                    key: note_key(who, &cat),
                });
            }
        }
    }
    for op in ops {
        ctx.persist(ModuleOp { ns: NS.into(), op });
    }
    if deleted {
        ctx.out
            .info(ctx.actor, format!("Note '{cat}' on {target_name} deleted."));
    } else {
        ctx.out
            .info(ctx.actor, format!("Note '{cat}' set on {target_name}."));
    }
    Ok(())
}

fn note_read(ctx: &mut Ctx<'_>, who: ObjId, cat: &SmolStr) -> Result<(), CmdError> {
    let staff = is_notes_staff(ctx.w, ctx.actor);
    let visible: Vec<Note> = ctx
        .w
        .module_state::<JobsState>()
        .map(|st| {
            let mut out = Vec::new();
            if let Some(n) = st.notes.get(&(who, false, cat.clone()))
                && may_see_note(ctx.w, ctx.actor, n)
            {
                out.push(n.clone());
            }
            if staff
                && let Some(n) = st.notes.get(&(who, true, cat.clone()))
                && may_see_note(ctx.w, ctx.actor, n)
            {
                out.push(n.clone());
            }
            out
        })
        .unwrap_or_default();
    if visible.is_empty() {
        return Err(CmdError::msg("No such note."));
    }
    for note in visible {
        let author = Some(obj_ref(ctx.w, note.author));
        ctx.out.info(
            ctx.actor,
            format!(
                "Note '{cat}' on {} (by {}{}{}):",
                display_name(ctx.w, who),
                display_name(ctx.w, note.author),
                if note.staff_only { ", staff-only" } else { "" },
                note.approved.as_ref().map_or_else(String::new, |a| {
                    format!(", approved by {}", display_name(ctx.w, a.by))
                })
            ),
        );
        ctx.out
            .player_text_to_actor(ctx.actor, "system", "", &note.text, "", author);
    }
    Ok(())
}

fn note_list(ctx: &mut Ctx<'_>, who: ObjId) -> Result<(), CmdError> {
    if !is_notes_staff(ctx.w, ctx.actor) && who != ctx.actor {
        return Err(CmdError::msg("Permission denied."));
    }
    let rows = note_rows(ctx.w, ctx.actor, who);
    if rows.is_empty() {
        ctx.out.info(
            ctx.actor,
            format!("No notes on {}.", display_name(ctx.w, who)),
        );
        return Ok(());
    }
    ctx.out
        .info(ctx.actor, format!("Notes on {}:", display_name(ctx.w, who)));
    for (before, text) in rows {
        ctx.out
            .player_text_to_actor(ctx.actor, "system", &before, &text, "", None);
    }
    Ok(())
}

fn cmd_notes(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let rows = note_rows(ctx.w, ctx.actor, ctx.actor);
    if rows.is_empty() {
        ctx.out.info(ctx.actor, "You have no notes.");
        return Ok(());
    }
    ctx.out.info(ctx.actor, "Your notes:");
    for (before, text) in rows {
        ctx.out
            .player_text_to_actor(ctx.actor, "system", &before, &text, "", None);
    }
    Ok(())
}

/// The notes on `who` that `viewer` may see, by category.
fn visible_notes(w: &World, viewer: ObjId, who: ObjId) -> Vec<&Note> {
    let Some(st) = w.module_state::<JobsState>() else {
        return Vec::new();
    };
    let mut notes: Vec<&Note> = st
        .notes
        .range((who, false, SmolStr::default())..)
        .take_while(|((owner, _, _), _)| *owner == who)
        .map(|(_, note)| note)
        .filter(|note| may_see_note(w, viewer, note))
        .collect();
    notes.sort_by(|a, b| (&a.category, a.staff_only).cmp(&(&b.category, b.staff_only)));
    notes
}

/// One of a character's own notes, as [`own_notes`] gives it.
#[derive(Clone, Debug)]
pub struct OwnNote<'w> {
    /// The note.
    pub note: &'w Note,
    /// The line with which `+note me/<category>=` refuses to rewrite or to delete it, if it does.
    /// The command asks the same for both.
    pub blocked: Option<String>,
}

/// `who`'s own notes that they may read, by category, as `+notes` prints them. A staff-only note is
/// never among them: not for a player, who may not know of it, and not for staff either, whom
/// `+notes` shows their own.
#[must_use]
pub fn own_notes(w: &World, who: ObjId) -> Vec<OwnNote<'_>> {
    let Some(st) = w.module_state::<JobsState>() else {
        return Vec::new();
    };
    let staff = is_notes_staff(w, who);
    let name = display_name(w, who);
    let check = |note: &Note| {
        let cat = validate_note_category(&note.category)?;
        written_note(st, staff, who, &name, &cat, StaffFlag::Keep)
    };
    visible_notes(w, who, who)
        .into_iter()
        .filter(|note| !note.staff_only)
        .map(|note| OwnNote {
            note,
            blocked: check(note).err(),
        })
        .collect()
}

/// The note-list rows for `who` that `viewer` may see: the game's words, then
/// the note's own text.
fn note_rows(w: &World, viewer: ObjId, who: ObjId) -> Vec<(String, String)> {
    let row = |n: &Note| {
        let mut markers = String::new();
        if n.staff_only {
            markers.push_str(" [staff-only]");
        }
        if n.approved.is_some() {
            markers.push_str(" [approved]");
        } else {
            markers.push_str(" [unapproved]");
        }
        (format!("  {:<16}{markers}  ", n.category), n.text.clone())
    };
    visible_notes(w, viewer, who).into_iter().map(row).collect()
}
