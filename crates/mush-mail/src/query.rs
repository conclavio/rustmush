//! Web `Req` hydration for `@mail` (M4): the `"mail.list"` query handler,
//! registered via
//! [`Registrar::query_handler`](mush_core::Registrar::query_handler) and
//! invoked by the engine's `Inbound::Query` handling.
//!
//! **Asking for a letter does not mark it as read.** Queries are read-only by
//! contract, and marking an entry Read (with its `read_at`) must write through
//! with command atomicity. So a client that shows the letter it asked for also
//! submits the ordinary `Line("@mail id:<n>")` command.

use mush_core::output::primary_name;
use mush_core::{ObjId, QueryHandler, Role, World, perm};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use smol_str::SmolStr;

use crate::data::{
    ARCHIVE, INBOX, MAIL_LIST_PAGE_SIZE, MAIL_QUERY_MAX_LIMIT, MailState, MailStatus, SENT,
};

fn err(msg: impl Into<String>) -> RichText {
    RichText::tag("error", msg)
}

fn person(w: &World, id: ObjId) -> serde_json::Value {
    let name = w
        .get(id)
        .map_or("(vanished)", |object| primary_name(&object.name));
    serde_json::json!({ "id": id.to_string(), "name": name })
}

/// One letter in `owner`'s own box, with what `@mail id:<n>` prints of it.
fn letter(w: &World, st: &MailState, owner: ObjId, id: u64) -> Option<serde_json::Value> {
    let (m, _) = st.letter(owner, id)?;
    Some(serde_json::json!({
        "id": m.id,
        "from": person(w, m.from),
        "to": m.to.iter().map(|&to| person(w, to)).collect::<Vec<_>>(),
        "sent_utc": m.sent_at,
        "subject": m.subject,
        "body": m.body,
        "reply_to": m.reply_to,
        "delivery_text": st.delivery_text(owner, id),
    }))
}

/// `"mail.list"` — the mail panel keyframe: every folder with its
/// message/unread counts, plus the entries of one folder.
///
/// Params: `{ "folder": <name | null>, "message_id": <id | null> }`
/// ([`Query::MailList`](mush_proto::Query::MailList) carries the folder alone,
/// and a subscribe to `mail` carries both). `null` lists the inbox. The
/// hidden `trash` folder may be requested explicitly (so mis-deletes can be
/// recovered from the panel) but is never included in the folder summaries,
/// matching `@mail/folder`.
///
/// Reply payload: `Panel { feed: "mail", kind: Keyframe, data: {
///   "folder": <listed folder>,
///   "folders": [ { name, count, unread } ],
///   "entries": [ { index, id, from: { id, name }, subject, status,
///                  sent_at, reply_to } ],
///   "quota": { used, max } | null,  // null for quota-exempt staff
///   "message": { id, from, to: [ { id, name } ], sent_utc, subject, body,
///                reply_to, delivery_text } | null
/// } }`.
///
/// `message` is there only when `message_id` was asked for. It is the letter
/// with that id in the actor's own box, in any folder, or null.
///
/// `index` is the 1-based position `@mail <n>` resolves in the player's
/// **current** folder, which can be another one than the folder listed here.
/// So a panel row names its message by `id`: `Line("@mail id:<id>")`.
pub struct ListQuery;

impl QueryHandler for ListQuery {
    fn query(
        &self,
        w: &World,
        actor: ObjId,
        params: &serde_json::Value,
    ) -> Result<OutputEvent, RichText> {
        let st = w
            .module_state::<MailState>()
            .ok_or_else(|| err("Mail is not loaded."))?;
        let folder = params
            .get("folder")
            .and_then(serde_json::Value::as_str)
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .map_or_else(|| INBOX.to_string(), str::to_lowercase);
        if !st.folder_exists(actor, &folder) {
            return Err(err(format!("MAIL: No folder named {folder}.")));
        }

        // Folder summaries: the built-ins then the player's own, exactly
        // the `@mail/folder` listing (trash stays hidden).
        let mut names: Vec<String> = [INBOX, SENT, ARCHIVE]
            .iter()
            .map(ToString::to_string)
            .collect();
        names.extend(st.user_folders(actor).iter().map(ToString::to_string));
        let folders: Vec<serde_json::Value> = names
            .iter()
            .map(|f| {
                let ids = st.folder_ids(actor, f);
                let unread = ids
                    .iter()
                    .filter(|&&id| st.entry(actor, id).is_some_and(|e| e.status.is_unread()))
                    .count();
                serde_json::json!({ "name": f, "count": ids.len(), "unread": unread })
            })
            .collect();

        let limit = params
            .get("limit")
            .and_then(serde_json::Value::as_u64)
            .and_then(|v| usize::try_from(v).ok())
            .map_or(MAIL_LIST_PAGE_SIZE, |n| n.clamp(1, MAIL_QUERY_MAX_LIMIT));
        let offset = match params
            .get("offset")
            .and_then(serde_json::Value::as_u64)
            .and_then(|v| usize::try_from(v).ok())
        {
            Some(off) => off,
            None => params
                .get("page")
                .and_then(serde_json::Value::as_u64)
                .and_then(|v| usize::try_from(v).ok())
                .map_or(0, |p| p.saturating_sub(1).saturating_mul(limit)),
        };

        let ids = st.folder_ids(actor, &folder);
        let total = ids.len();
        let entries: Vec<serde_json::Value> = ids
            .iter()
            .enumerate()
            .skip(offset)
            .take(limit)
            .filter_map(|(i, &id)| {
                let e = st.entry(actor, id)?;
                let m = st.message(id)?;
                let status = match e.status {
                    MailStatus::Urgent => "urgent",
                    MailStatus::Unread => "unread",
                    MailStatus::Read => "read",
                };
                Some(serde_json::json!({
                    "index": i + 1,
                    "id": m.id,
                    "from": person(w, m.from),
                    "subject": m.subject,
                    "status": status,
                    "sent_at": m.sent_at,
                    "reply_to": m.reply_to,
                    "delivery": st.delivery_text(actor, id),
                }))
            })
            .collect();
        let has_more = offset.saturating_add(entries.len()) < total;

        // Staff are quota-exempt, mirroring the send path.
        let quota = if perm::has_role(w, actor, Role::Wizard) {
            serde_json::Value::Null
        } else {
            serde_json::json!({ "used": st.entry_count(actor), "max": st.quota() })
        };

        let mut data = serde_json::json!({
            "folder": folder,
            "folders": folders,
            "entries": entries,
            "total": total,
            "offset": offset,
            "limit": limit,
            "has_more": has_more,
            "quota": quota,
        });
        if let Some(id) = params.get("message_id").filter(|id| !id.is_null()) {
            let message = id.as_u64().and_then(|id| letter(w, st, actor, id));
            data["message"] = serde_json::json!(message);
        }

        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static("mail"),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}
