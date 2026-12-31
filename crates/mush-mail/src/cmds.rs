//! The `@mail` command surface, message delivery, and the compose input
//! context.
//!
//! One registered command, switch-routed (`@mail/send`, `@mail/quick`, …).
//! Message numbers (`<n>`) are always 1-based positions in the actor's
//! **current folder** listing — the classic MUSH convention (they shift
//! when messages are filed elsewhere; ids in headers are stable).

use mush_core::output::display_name;
use mush_core::{
    CmdError, ContextOutcome, Ctx, Flags, InputContext, ObjId, ObjKind, Powers, Role, World, perm,
};
use mush_proto::{InputMode, PromptSpec, RichText};
use smol_str::SmolStr;

use crate::data::{
    self, ARCHIVE, INBOX, MAIL_LIST_PAGE_SIZE, MAX_MAIL_BODY_BYTES, MAX_MAIL_BODY_LINES,
    MAX_MAIL_RECIPIENTS, MAX_TRASH_ENTRIES, MAX_USER_FOLDERS, MailState, MailStatus, SENT, TRASH,
    is_builtin_folder, valid_folder_name,
};
use crate::date::{format_date, format_datetime};

/// Shared view of the mail state slot (installed at registration; its
/// absence is a wiring bug).
fn state<'a>(ctx: &'a Ctx<'_>) -> &'a MailState {
    ctx.state::<MailState>().expect("mail state slot installed")
}

/// Mutable view of the mail state slot.
fn state_mut<'a>(ctx: &'a mut Ctx<'_>) -> &'a mut MailState {
    ctx.state_mut::<MailState>()
        .expect("mail state slot installed")
}

/// The `@mail` handler: routes on switches, defaults to list/read.
pub(crate) fn mail_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("list") {
        return list_cmd(ctx);
    }
    if ctx.switches.has("send") {
        return send_cmd(ctx);
    }
    if ctx.switches.has("quick") {
        return quick_cmd(ctx);
    }
    if ctx.switches.has("replyall") {
        return reply_cmd(ctx, true);
    }
    if ctx.switches.has("reply") {
        return reply_cmd(ctx, false);
    }
    if ctx.switches.has("fwd") {
        return fwd_cmd(ctx);
    }
    if ctx.switches.has("file") {
        return file_cmd(ctx);
    }
    if ctx.switches.has("folder") {
        return folder_cmd(ctx);
    }
    if ctx.switches.has("newfolder") {
        return newfolder_cmd(ctx);
    }
    if ctx.switches.has("rmfolder") {
        return rmfolder_cmd(ctx);
    }
    if ctx.switches.has("delete") {
        return delete_cmd(ctx);
    }
    if ctx.switches.has("purge") {
        return purge_cmd(ctx);
    }
    if ctx.switches.has("unread") {
        return unread_cmd(ctx);
    }
    if ctx.switches.has("urgent") {
        return Err(CmdError::msg(
            "MAIL: /urgent modifies /send, /quick, /reply, /replyall, or /fwd.",
        ));
    }
    let arg = ctx.args.raw().to_string();
    if arg.is_empty() {
        list_cmd(ctx)
    } else {
        read_cmd(ctx, &arg)
    }
}

// ----------------------------------------------------------------------
// Shared helpers
// ----------------------------------------------------------------------

/// Comma-separated display names.
fn name_list(w: &World, ids: &[ObjId]) -> String {
    ids.iter()
        .map(|&i| display_name(w, i))
        .collect::<Vec<_>>()
        .join(", ")
}

/// Parse a 1-based message number.
fn parse_index(arg: &str) -> Result<usize, CmdError> {
    arg.trim()
        .parse::<usize>()
        .ok()
        .filter(|n| *n >= 1)
        .ok_or_else(|| CmdError::msg("MAIL: Expected a message number from the current folder."))
}

/// Resolve a message argument to its number in its folder and its mail id. The
/// argument is a number, counted in the actor's current folder, or `id:<id>`,
/// which names one message of the actor's mailbox in any folder.
fn resolve_msg(ctx: &Ctx<'_>, arg: &str) -> Result<(usize, u64), CmdError> {
    let st = state(ctx);
    if let Some(id) = arg.trim().strip_prefix("id:") {
        return id
            .parse::<u64>()
            .ok()
            .and_then(|id| {
                let e = st.entry(ctx.actor, id)?;
                let ids = st.folder_ids(ctx.actor, &e.folder);
                Some((ids.iter().position(|&i| i == id)? + 1, id))
            })
            .ok_or_else(|| CmdError::msg("MAIL: You have no message with that id."));
    }
    let n = parse_index(arg)?;
    let folder = st.current_folder(ctx.actor);
    let ids = st.folder_ids(ctx.actor, folder);
    ids.get(n - 1)
        .map(|&id| (n, id))
        .ok_or_else(|| CmdError::msg(format!("MAIL: No message {n} in folder {folder}.")))
}

/// Whether `actor` is allowed to resolve and address `target` as a mail
/// recipient without enumerating `GOING`, `DARK`, or hidden remote NPCs via
/// unscoped `#dbref` lookups (P2-MOD-74).
fn can_resolve_recipient(w: &World, actor: ObjId, target: ObjId) -> bool {
    let Some(o) = w.get(target) else {
        return false;
    };
    if !o.kind.is_actor() || o.flags.contains(Flags::GOING) {
        return false;
    }
    if target == actor || perm::has_role(w, actor, Role::Royalty) {
        return true;
    }
    if o.flags.contains(Flags::DARK) && !perm::has_power(w, actor, Powers::SEE_HIDDEN) {
        return false;
    }
    if o.kind == ObjKind::Npc {
        if perm::controls(w, actor, target) {
            return true;
        }
        let actor_loc = w.get(actor).and_then(|a| a.location);
        return actor_loc.is_some() && o.location == actor_loc;
    }
    true
}

/// Resolve a recipient list: names (or `*name` / `#dbref`) separated by
/// commas and/or whitespace, deduplicated. Unknown or unauthorized targets
/// produce one uniform refusal and abort the send.
fn parse_recipients(w: &World, actor: ObjId, spec: &str) -> Result<Vec<ObjId>, CmdError> {
    let mut out: Vec<ObjId> = Vec::new();
    let mut unknown: Vec<String> = Vec::new();
    for tok in spec
        .split(|c: char| c == ',' || c.is_whitespace())
        .map(str::trim)
        .filter(|s| !s.is_empty())
    {
        let name = tok.trim_start_matches('*');
        let found = if let Some(num) = name.strip_prefix('#') {
            num.parse::<u32>().ok().map(ObjId)
        } else {
            w.resolve_player(name)
        };
        match found.filter(|&i| can_resolve_recipient(w, actor, i)) {
            Some(i) => {
                if !out.contains(&i) {
                    if out.len() >= MAX_MAIL_RECIPIENTS {
                        return Err(CmdError::msg(format!(
                            "MAIL: A message may have at most {MAX_MAIL_RECIPIENTS} recipients."
                        )));
                    }
                    out.push(i);
                }
            }
            None => unknown.push(tok.to_string()),
        }
    }
    if !unknown.is_empty() {
        return Err(CmdError::msg(format!(
            "MAIL: No such player: {}.",
            unknown.join(", ")
        )));
    }
    if out.is_empty() {
        return Err(CmdError::msg("MAIL: Whom do you want to mail?"));
    }
    Ok(out)
}

// ----------------------------------------------------------------------
// Delivery (send/quick/fwd and compose completion all land here)
// ----------------------------------------------------------------------

/// Queue all mail paths through the durable source/transport handoff.
pub(crate) fn deliver(
    ctx: &mut Ctx<'_>,
    to: &[ObjId],
    subject: &str,
    body: &str,
    reply_to: Option<u64>,
    urgent: bool,
) -> Result<(), CmdError> {
    crate::transit::submit(ctx, to, subject, body, reply_to, urgent)
}

// ----------------------------------------------------------------------
// Compose input context
// ----------------------------------------------------------------------

/// The multi-line compose mode pushed by `@mail/send` and `@mail/reply`.
///
/// While on top of the input stack it captures every line as body text.
/// `--` alone sends and pops; `~p` previews; `~q` is the stack's own hard
/// escape (this context never sees it). Lines arrive trimmed (dispatch
/// trims all input).
pub(crate) struct Compose {
    /// Validated recipients (re-checked at send time).
    pub(crate) to: Vec<ObjId>,
    /// Subject line.
    pub(crate) subject: String,
    /// Reply chain link, when composing via `/reply`.
    pub(crate) reply_to: Option<u64>,
    /// Whether the message delivers with urgent status.
    pub(crate) urgent: bool,
    /// Body lines collected so far.
    pub(crate) lines: Vec<String>,
    /// UTF-8 bytes retained by `lines`, including their join separators.
    pub(crate) body_bytes: usize,
}

impl InputContext for Compose {
    fn prompt(&self, _w: &World) -> PromptSpec {
        PromptSpec {
            mode: InputMode::Normal,
            text: Some(RichText::plain("Mail>")),
        }
    }

    fn feed(&mut self, ctx: &mut Ctx<'_>, line: &str) -> ContextOutcome {
        if line == "--" {
            let body = self.lines.join("\n");
            if let Err(e) = deliver(
                ctx,
                &self.to,
                &self.subject,
                &body,
                self.reply_to,
                self.urgent,
            ) {
                ctx.out.error(ctx.actor, e.to_string());
            }
            return ContextOutcome::Pop;
        }
        if line.eq_ignore_ascii_case("~p") {
            let me = ctx.actor;
            let to = name_list(ctx.w, &self.to);
            ctx.out.info(me, "MAIL: --- preview ---");
            ctx.out.info(me, format!("MAIL: To: {to}"));
            ctx.out.info(
                me,
                format!(
                    "MAIL: Subject: {}{}",
                    self.subject,
                    if self.urgent { " (urgent)" } else { "" }
                ),
            );
            for l in &self.lines {
                ctx.out.info(me, l.clone());
            }
            ctx.out.info(
                me,
                format!(
                    "MAIL: --- {} line(s); \"--\" sends, \"~q\" aborts ---",
                    self.lines.len()
                ),
            );
            return ContextOutcome::Consumed;
        }
        let separator = usize::from(!self.lines.is_empty());
        let Some(next_bytes) = self
            .body_bytes
            .checked_add(separator)
            .and_then(|n| n.checked_add(line.len()))
        else {
            ctx.out.error(ctx.actor, "MAIL: Message body is too large.");
            return ContextOutcome::Consumed;
        };
        if self.lines.len() >= MAX_MAIL_BODY_LINES || next_bytes > MAX_MAIL_BODY_BYTES {
            ctx.out.error(
                ctx.actor,
                format!(
                    "MAIL: Message body is limited to {MAX_MAIL_BODY_LINES} lines and \
                     {MAX_MAIL_BODY_BYTES} UTF-8 bytes; this line was not added."
                ),
            );
            return ContextOutcome::Consumed;
        }
        self.lines.push(line.to_string());
        self.body_bytes = next_bytes;
        ContextOutcome::Consumed
    }
}

/// Announce and push a compose context.
fn start_compose(
    ctx: &mut Ctx<'_>,
    to: Vec<ObjId>,
    subject: String,
    reply_to: Option<u64>,
    urgent: bool,
) -> Result<(), CmdError> {
    data::validate_message_content(&to, &subject, "")
        .map_err(|detail| CmdError::msg(format!("MAIL: Invalid message: {detail}.")))?;
    let names = name_list(ctx.w, &to);
    ctx.out.info(
        ctx.actor,
        format!(
            "MAIL: Composing to {names} -- subject: {subject}{}",
            if urgent { " (urgent)" } else { "" }
        ),
    );
    ctx.out.info(
        ctx.actor,
        "MAIL: Type your message; \"--\" alone sends, \"~p\" previews, \"~q\" aborts.",
    );
    ctx.push_input_context(Box::new(Compose {
        to,
        subject,
        reply_to,
        urgent,
        lines: Vec::new(),
        body_bytes: 0,
    }));
    Ok(())
}

// ----------------------------------------------------------------------
// Subcommands
// ----------------------------------------------------------------------

fn send_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let subject = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .ok_or_else(|| CmdError::msg("MAIL: Usage: @mail/send <players>=<subject>"))?
        .to_string();
    let to = parse_recipients(ctx.w, ctx.actor, ctx.args.lhs())?;
    let urgent = ctx.switches.has("urgent");
    start_compose(ctx, to, subject, None, urgent)
}

fn quick_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let usage = || CmdError::msg("MAIL: Usage: @mail/quick <players>=<subject>/<body>");
    let rhs = ctx.args.rhs().map(str::to_string).ok_or_else(usage)?;
    let (subject, body) = rhs.split_once('/').ok_or_else(usage)?;
    let (subject, body) = (subject.trim(), body.trim());
    if subject.is_empty() {
        return Err(usage());
    }
    let to = parse_recipients(ctx.w, ctx.actor, ctx.args.lhs())?;
    let urgent = ctx.switches.has("urgent");
    deliver(ctx, &to, subject, body, None, urgent)
}

fn reply_cmd(ctx: &mut Ctx<'_>, all: bool) -> Result<(), CmdError> {
    let (_, msg_id) = resolve_msg(ctx, ctx.args.lhs())?;
    let (orig_from, orig_to, orig_subject) = {
        let m = state(ctx)
            .message(msg_id)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?;
        (m.from, m.to.clone(), m.subject.clone())
    };
    let me = ctx.actor;
    let mut to: Vec<ObjId> = Vec::new();
    let candidates =
        std::iter::once(orig_from).chain(if all { orig_to.clone() } else { Vec::new() });
    for id in candidates {
        if id != me && !to.contains(&id) {
            to.push(id);
        }
    }
    if to.is_empty() {
        // Replying to your own message: back to its recipients — or to
        // yourself when you were the only recipient.
        for id in orig_to {
            if id != me && !to.contains(&id) {
                to.push(id);
            }
        }
        if to.is_empty() {
            to.push(me);
        }
    }
    let subject = if orig_subject.to_ascii_lowercase().starts_with("re:") {
        orig_subject
    } else {
        format!("Re: {orig_subject}")
    };
    let urgent = ctx.switches.has("urgent");
    start_compose(ctx, to, subject, Some(msg_id), urgent)
}

fn fwd_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (_, msg_id) = resolve_msg(ctx, ctx.args.lhs())?;
    let players = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .ok_or_else(|| CmdError::msg("MAIL: Usage: @mail/fwd <n>=<players>"))?
        .to_string();
    let (orig_from, subject, body) = {
        let m = state(ctx)
            .message(msg_id)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?;
        (m.from, m.subject.clone(), m.body.clone())
    };
    let to = parse_recipients(ctx.w, ctx.actor, &players)?;
    let subject = if subject.to_ascii_lowercase().starts_with("fwd:") {
        subject
    } else {
        format!("Fwd: {subject}")
    };
    let body = format!(
        "[Forwarded from {}]\n{body}",
        display_name(ctx.w, orig_from)
    );
    let urgent = ctx.switches.has("urgent");
    deliver(ctx, &to, &subject, &body, None, urgent)
}

fn read_cmd(ctx: &mut Ctx<'_>, arg: &str) -> Result<(), CmdError> {
    let (n, msg_id) = resolve_msg(ctx, arg)?;
    let me = ctx.actor;
    let (msg, folder, was_urgent) = {
        let (m, e) = state(ctx)
            .letter(me, msg_id)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?;
        (m.clone(), e.folder.clone(), e.status == MailStatus::Urgent)
    };
    let from_name = display_name(ctx.w, msg.from);
    let author = Some(mush_core::obj_ref(ctx.w, msg.from));
    let to_names = name_list(ctx.w, &msg.to);
    ctx.out
        .info(me, format!("MAIL: Message {n} in {folder} (id {})", msg.id));
    // Marked like the subject, so that no client puts who wrote to whom on a wall.
    for (field, names) in [("From:    ", from_name), ("To:      ", to_names)] {
        ctx.out
            .player_text_to_actor(me, "system", field, &names, "", None);
    }
    ctx.out
        .info(me, format!("Date:    {}", format_datetime(msg.sent_at)));
    ctx.out.player_text_to_actor(
        me,
        "system",
        "Subject: ",
        &msg.subject,
        if was_urgent { " (urgent)" } else { "" },
        author.clone(),
    );
    if let Some(r) = msg.reply_to {
        ctx.out.info(me, format!("In-Reply-To: message id {r}"));
    }
    if let Some(delivery) = state(ctx).delivery_text(me, msg_id) {
        ctx.out.info(me, format!("Transit: {delivery}"));
    }
    ctx.out.info(me, "----");
    // Marked as the sender's words: a body can hold its own `----` and copies of
    // any line the game prints.
    for line in msg.body.lines() {
        ctx.out
            .player_text_to_actor(me, "system", "", line, "", author.clone());
    }
    ctx.out.info(me, "----");
    // Mark read (write-through only when the status actually changed).
    let now = ctx.w.now();
    let op = {
        let st = state_mut(ctx);
        let e = st.entry_mut(me, msg_id).expect("resolved entry exists");
        if e.status.is_unread() {
            e.status = MailStatus::Read;
            e.read_at = Some(now);
            Some(data::entry_op(e))
        } else {
            None
        }
    };
    if let Some(op) = op {
        ctx.persist(op);
    }
    Ok(())
}

fn list_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let raw_page = ctx.args.raw().trim();
    let page = if raw_page.is_empty() {
        1usize
    } else {
        raw_page
            .parse::<usize>()
            .ok()
            .filter(|n| *n >= 1)
            .ok_or_else(|| CmdError::msg("MAIL: Page number must be a positive integer."))?
    };
    let (folder, total, unread, start, rows) = {
        let st = state(ctx);
        let folder = st.current_folder(me).to_string();
        let ids = st.folder_ids(me, &folder);
        let total = ids.len();
        let unread = ids
            .iter()
            .filter(|&&id| st.entry(me, id).is_some_and(|e| e.status.is_unread()))
            .count();
        let start = page.saturating_sub(1).saturating_mul(MAIL_LIST_PAGE_SIZE);
        let rows: Vec<(usize, char, ObjId, String, String)> = ids
            .iter()
            .enumerate()
            .skip(start)
            .take(MAIL_LIST_PAGE_SIZE)
            .filter_map(|(i, &id)| {
                let e = st.entry(me, id)?;
                let m = st.message(id)?;
                let flag = match e.status {
                    MailStatus::Urgent => '!',
                    MailStatus::Unread => 'U',
                    MailStatus::Read => '-',
                };
                Some((
                    i + 1,
                    flag,
                    m.from,
                    st.delivery_text(me, id)
                        .map_or_else(|| m.subject.clone(), |d| format!("{} [{d}]", m.subject)),
                    format_date(m.sent_at),
                ))
            })
            .collect();
        (folder, total, unread, start, rows)
    };
    if total == 0 {
        ctx.out.info(me, format!("MAIL: Folder {folder} is empty."));
        return Ok(());
    }
    let total_pages = total.div_ceil(MAIL_LIST_PAGE_SIZE);
    if page > total_pages {
        ctx.out.info(
            me,
            format!(
                "MAIL: No messages on page {page} of {folder} (pages 1-{total_pages}, {total} total)."
            ),
        );
        return Ok(());
    }
    let shown = rows.len();
    ctx.out.info(me, format!("--- MAIL: {folder} ---"));
    for (n, flag, from, subject, date) in rows {
        let author = mush_core::obj_ref(ctx.w, from);
        let from = &author.name;
        ctx.out.player_text_to_actor(
            me,
            "system",
            &format!("{n:>3} {flag} {from:<14.14} "),
            &subject,
            &format!(" {date}"),
            Some(author.clone()),
        );
    }
    if total <= MAIL_LIST_PAGE_SIZE && page == 1 {
        ctx.out.info(
            me,
            format!(
                "--- {total} message{}, {unread} unread ---",
                if total == 1 { "" } else { "s" }
            ),
        );
    } else {
        let end = start.saturating_add(shown);
        ctx.out.info(
            me,
            format!(
                "--- {}-{end} of {total} messages, {unread} unread (page {page}/{total_pages}; @mail/list <page>) ---",
                start + 1
            ),
        );
    }
    Ok(())
}

fn folder_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let arg = ctx.args.lhs().trim().to_lowercase();
    if arg.is_empty() {
        // Listing: the three visible built-ins plus user folders (trash is
        // hidden; it can still be switched to by name).
        let lines: Vec<String> = {
            let st = state(ctx);
            let current = st.current_folder(me).to_string();
            let mut names: Vec<String> = [INBOX, SENT, ARCHIVE]
                .iter()
                .map(ToString::to_string)
                .collect();
            names.extend(st.user_folders(me).iter().map(ToString::to_string));
            names
                .iter()
                .map(|f| {
                    let ids = st.folder_ids(me, f);
                    let unread = ids
                        .iter()
                        .filter(|&&id| st.entry(me, id).is_some_and(|e| e.status.is_unread()))
                        .count();
                    format!(
                        "MAIL: {} {f} ({} message{}, {unread} unread)",
                        if *f == current { "*" } else { " " },
                        ids.len(),
                        if ids.len() == 1 { "" } else { "s" }
                    )
                })
                .collect()
        };
        for l in lines {
            ctx.out.info(me, l);
        }
        return Ok(());
    }
    if !state(ctx).folder_exists(me, &arg) {
        return Err(CmdError::msg(format!("MAIL: No folder named {arg}.")));
    }
    state_mut(ctx).box_mut(me).current = SmolStr::new(&arg);
    ctx.out
        .info(me, format!("MAIL: Current folder is now {arg}."));
    Ok(())
}

fn newfolder_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let name = ctx.args.lhs().trim().to_lowercase();
    if !valid_folder_name(&name) {
        return Err(CmdError::msg(
            "MAIL: Folder names are 1-16 characters of a-z, 0-9, '-' and '_'.",
        ));
    }
    if is_builtin_folder(&name) {
        return Err(CmdError::msg(format!("MAIL: {name} is a built-in folder.")));
    }
    let op = {
        let st = state_mut(ctx);
        let b = st.box_mut(me);
        if b.folders.iter().any(|f| f.as_str() == name) {
            return Err(CmdError::msg(format!(
                "MAIL: Folder {name} already exists."
            )));
        }
        if b.folders.len() >= MAX_USER_FOLDERS {
            return Err(CmdError::msg(format!(
                "MAIL: You may create at most {MAX_USER_FOLDERS} folders."
            )));
        }
        b.folders.push(SmolStr::new(&name));
        data::folders_op(me, &b.folders)
    };
    ctx.persist(op);
    ctx.out.info(me, format!("MAIL: Folder {name} created."));
    Ok(())
}

fn rmfolder_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let name = ctx.args.lhs().trim().to_lowercase();
    {
        let st = state(ctx);
        if !st.user_folders(me).iter().any(|f| f.as_str() == name) {
            return Err(CmdError::msg(format!(
                "MAIL: No such folder {name}. (Built-in folders cannot be removed.)"
            )));
        }
        if !st.folder_ids(me, &name).is_empty() {
            return Err(CmdError::msg(format!("MAIL: Folder {name} is not empty.")));
        }
    }
    let op = {
        let st = state_mut(ctx);
        let b = st.box_mut(me);
        b.folders.retain(|f| f.as_str() != name);
        if b.current == name {
            b.current = SmolStr::new(INBOX);
        }
        data::folders_op(me, &b.folders)
    };
    ctx.persist(op);
    ctx.out.info(me, format!("MAIL: Folder {name} removed."));
    Ok(())
}

fn file_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let (n, msg_id) = resolve_msg(ctx, ctx.args.lhs())?;
    let folder = ctx
        .args
        .rhs()
        .map(|s| s.trim().to_lowercase())
        .filter(|s| !s.is_empty())
        .ok_or_else(|| CmdError::msg("MAIL: Usage: @mail/file <n>=<folder>"))?;
    if !state(ctx).folder_exists(me, &folder) {
        return Err(CmdError::msg(format!("MAIL: No folder named {folder}.")));
    }
    move_entry(ctx, me, msg_id, &folder)?;
    ctx.out
        .info(me, format!("MAIL: Message {n} filed in {folder}."));
    Ok(())
}

fn delete_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let (n, msg_id) = resolve_msg(ctx, ctx.args.lhs())?;
    if state(ctx)
        .entry(me, msg_id)
        .is_some_and(|e| e.folder == TRASH)
    {
        return Err(CmdError::msg("MAIL: That message is already in the trash."));
    }
    move_entry(ctx, me, msg_id, TRASH)?;
    ctx.out.info(
        me,
        format!(
            "MAIL: Message {n} moved to trash. \
             (\"@mail/folder trash\" to review, \"@mail/purge\" to empty.)"
        ),
    );
    Ok(())
}

/// `@mail/purge`: empty the trash for good. Entries are deleted outright;
/// a message document whose last referencing entry was just purged is
/// deleted too (other recipients' copies keep theirs alive).
fn purge_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let trashed: Vec<u64> = state(ctx).folder_ids(me, TRASH);
    if trashed.is_empty() {
        ctx.out.info(me, "MAIL: Your trash is already empty.");
        return Ok(());
    }
    let mut ops = Vec::new();
    {
        let st = state_mut(ctx);
        for &id in &trashed {
            st.remove_entry(me, id);
            ops.push(data::del_op(data::box_key(me, id)));
            if !st.msg_referenced(id) && st.remove_msg(id).is_some() {
                ops.push(data::del_op(data::msg_key(id)));
            }
        }
    }
    for op in ops {
        ctx.persist(op);
    }
    let n = trashed.len();
    ctx.out.info(
        me,
        format!(
            "MAIL: {n} message{} purged from trash.",
            if n == 1 { "" } else { "s" }
        ),
    );
    Ok(())
}

fn unread_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = ctx.actor;
    let (n, msg_id) = resolve_msg(ctx, ctx.args.lhs())?;
    let op = {
        let st = state_mut(ctx);
        let e = st
            .entry_mut(me, msg_id)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?;
        if e.status.is_unread() {
            return Err(CmdError::msg(format!(
                "MAIL: Message {n} is already unread."
            )));
        }
        e.status = MailStatus::Unread;
        e.read_at = None;
        data::entry_op(e)
    };
    ctx.persist(op);
    ctx.out
        .info(me, format!("MAIL: Message {n} marked unread."));
    Ok(())
}

/// Re-file one entry and queue its write-through op(s).
///
/// Moving an entry out of `TRASH` into an active folder enforces the owner's
/// active-folder mailbox quota (preventing trash-then-unfile quota bypasses).
/// Moving an entry into `TRASH` always succeeds even when active folders are
/// full, and auto-prunes the oldest trash entries past the trash cap so
/// soft-deleted mail cannot grow storage without bound.
fn move_entry(ctx: &mut Ctx<'_>, owner: ObjId, msg: u64, folder: &str) -> Result<(), CmdError> {
    let is_staff = perm::has_role(ctx.w, owner, Role::Wizard);
    let mut ops = Vec::new();
    {
        let st = state_mut(ctx);
        let was_in_trash = st
            .entry(owner, msg)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?
            .folder
            == TRASH;
        if was_in_trash && folder != TRASH && !is_staff && st.entry_count(owner) >= st.quota() {
            return Err(CmdError::msg(
                "MAIL: Your mailbox is full; free space before moving messages out of trash.",
            ));
        }
        let e = st
            .entry_mut(owner, msg)
            .ok_or_else(|| CmdError::msg("MAIL: That message no longer exists."))?;
        e.folder = SmolStr::new(folder);
        ops.push(data::entry_op(e));

        if folder == TRASH {
            let cap = if is_staff {
                MAX_TRASH_ENTRIES
            } else {
                st.trash_cap()
            };
            let trash_ids = st.folder_ids(owner, TRASH);
            let excess = trash_ids.len().saturating_sub(cap);
            if excess > 0 {
                let mut pruned = 0usize;
                for old_id in trash_ids {
                    if pruned >= excess {
                        break;
                    }
                    if old_id == msg {
                        continue;
                    }
                    st.remove_entry(owner, old_id);
                    ops.push(data::del_op(data::box_key(owner, old_id)));
                    if !st.msg_referenced(old_id) && st.remove_msg(old_id).is_some() {
                        ops.push(data::del_op(data::msg_key(old_id)));
                    }
                    pruned += 1;
                }
            }
        }
    }
    for op in ops {
        ctx.persist(op);
    }
    Ok(())
}
