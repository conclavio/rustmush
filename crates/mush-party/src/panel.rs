//! **The `party` feed** (doc 53c §3.10, unit CL.27): the reader's parties, the invitations they
//! hold, and what `+party` would let them do with each.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`.
//!
//! ## Who reads what
//!
//! - **`parties`** has the live parties that the reader is a member of, with what the bare
//!   `+party` prints of them, and how long each invitation stands. The contract behind a locked
//!   party is not in it.
//! - **`invitations`** has one row for each invitation the reader holds, with what its line in
//!   `+party` says: the party, who leads it and until when. The roster is not in it.
//! - Nobody reads more, staff included: they have `+party <id>`.
//!
//! [`mark_changed`] tells a reader to ask again. It asks the same rules, so an invited person does
//! not learn that something else happened in the party.
//!
//! ## What is copied from the port feeds
//!
//! The rules for a request, the header, the shape of a list, the most bytes of a frame and the cut of
//! its longest list to that are those of `crates/tacsim/src/port_feed_wire.rs`. This crate has no edge
//! to a game crate, and `mush-core` does not have them, so they stand here a second time. Two tests in
//! `crates/mush-server/tests/split_boundary/boot_parity.rs` hold both to them:
//! `the_party_feed_answers_by_the_rules_of_the_port_feeds` and
//! `the_party_feed_cuts_its_lists_by_the_rules_of_the_port_feeds`.

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CmdError, Flags, ObjId, ObjKind, PanelSectionHandle, QueryHandler, World};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Map, Value, json};
use smol_str::SmolStr;

use crate::commands::{
    LIST_CAP, accept_gate, create_gate, decline_gate, invite_gate, kick_gate, leader_gate,
    leave_gate,
};
use crate::module::PartyStore;
use crate::record::Party;

/// The feed's name, for a client to ask by.
pub const PARTY_FEED: &str = "party";

const SCHEMA_VERSION: u32 = 1;
const PARTIES: &str = "parties";
const INVITATIONS: &str = "invitations";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 2] = [PARTIES, INVITATIONS];
/// The most bytes a request may take, as at the port feeds.
const MAX_QUERY_PARAMS_BYTES: usize = 256;
/// The most bytes a frame may take, as at the port feeds.
const MAX_FRAME_BYTES: usize = 128 * 1024;

/// The counts behind `panel.changed`, one for each section. A state slot of its own, because boot
/// replaces the [`PartyStore`] whole.
#[derive(Clone, Debug)]
struct Counts {
    parties: PanelSectionHandle,
    invitations: PanelSectionHandle,
}

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PartyParams {
    #[serde(default)]
    sections: Option<Vec<String>>,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        parties: reg.panel_section("party/parties")?,
        invitations: reg.panel_section("party/invitations")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(PARTY_FEED)?);
    reg.query_handler(PARTY_FEED, Arc::new(PartyQuery(counts.clone())))?;
    reg.state(counts);
    Ok(())
}

struct PartyQuery(Counts);

impl QueryHandler for PartyQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        let asked =
            sections_of(w, actor, params).ok_or_else(|| RichText::plain("Invalid party query."))?;
        let store = w
            .module_state::<PartyStore>()
            .ok_or_else(|| RichText::plain("The party system is not running."))?;
        let mut sections = Map::new();
        let mut revisions = Map::new();
        let mut send = |name: &str, count: &PanelSectionHandle, section: Value| {
            let count = json!(count.revision(w, actor));
            revisions.insert(format!("{PARTY_FEED}/{name}"), count);
            sections.insert(name.to_owned(), section);
        };
        if asked.iter().any(|name| name == PARTIES) {
            send(PARTIES, &self.0.parties, parties(w, store, actor));
        }
        if asked.iter().any(|name| name == INVITATIONS) {
            let section = invitations(w, store, actor);
            send(INVITATIONS, &self.0.invitations, section);
        }
        let create_blocked = blocked(create_gate(store, actor));
        let mut data = json!({
            "schema": { "id": PARTY_FEED, "version": SCHEMA_VERSION },
            "enabled": true,
            "params": if params.is_null() { json!({}) } else { params.clone() },
            "now_ic": w.world_ic_now().at,
            "now_utc": w.now(),
            "revisions": revisions,
            "can_create": create_blocked.is_none(),
            "create_blocked_text": create_blocked,
        });
        if let Some(frame) = data.as_object_mut() {
            frame.extend(sections);
        }
        if !fit_frame(&mut data) {
            return Err(RichText::plain("Party payload too large."));
        }
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PARTY_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

/// The sections that `params` names, or none for a request that breaks a rule: the reader is no
/// player any more, it is too long, or it holds a parameter, a value or a name the feed does not
/// have.
fn sections_of(w: &World, actor: ObjId, params: &Value) -> Option<Vec<String>> {
    let plays = w
        .get(actor)
        .is_some_and(|o| o.kind == ObjKind::Player && !o.flags.contains(Flags::GOING));
    if !plays || encoded_len(params) > MAX_QUERY_PARAMS_BYTES {
        return None;
    }
    let asked = if params.is_null() {
        PartyParams::default()
    } else {
        serde_json::from_value(params.clone()).ok()?
    };
    let sections = asked.sections.unwrap_or_default();
    sections
        .iter()
        .all(|name| SECTIONS.contains(&name.as_str()))
        .then_some(sections)
}

// ---------------------------------------------------------------------------
// The sections
// ---------------------------------------------------------------------------

/// Whether `parties` lists `p` for `who`.
fn is_party_of(p: &Party, who: ObjId) -> bool {
    p.is_live() && p.is_member(who)
}

/// Whether `invitations` lists `p` for `who`.
fn is_inviting(p: &Party, who: ObjId) -> bool {
    p.is_live() && p.is_invited(who)
}

fn parties(w: &World, store: &PartyStore, who: ObjId) -> Value {
    capped(store.live_parties().filter(|p| is_party_of(p, who)), |p| {
        party_row(w, p, who)
    })
}

fn invitations(w: &World, store: &PartyStore, who: ObjId) -> Value {
    capped(store.live_parties().filter(|p| is_inviting(p, who)), |p| {
        invitation_row(w, p, who)
    })
}

/// One party, to its member `who`.
fn party_row(w: &World, p: &Party, who: ObjId) -> Value {
    let members: Vec<Value> = p
        .members
        .iter()
        .map(|m| {
            let kick_blocked = blocked(kick_gate(p, who, *m));
            json!({
                "id": m.to_string(),
                "name": name_of(w, *m),
                "role": p.role_of(*m),
                "can_kick": kick_blocked.is_none(),
                "kick_blocked_text": kick_blocked,
            })
        })
        .collect();
    let invited: Vec<Value> = p
        .invited
        .iter()
        .map(|i| {
            json!({
                "id": i.who.to_string(),
                "name": name_of(w, i.who),
                "expires_utc": i.expires_at,
            })
        })
        .collect();
    let invite_blocked = blocked(invite_gate(p, who));
    let leader_blocked = blocked(leader_gate(p, who));
    let leave_blocked = blocked(leave_gate(p, who));
    json!({
        "id": p.id,
        "name": p.name,
        "state": p.status.label(),
        "leader": { "id": p.leader.to_string(), "name": name_of(w, p.leader) },
        "members": members,
        "invited": invited,
        "can_invite": invite_blocked.is_none(),
        "invite_blocked_text": invite_blocked,
        "can_uninvite": leader_blocked.is_none(),
        "uninvite_blocked_text": leader_blocked,
        "can_set_role": leader_blocked.is_none(),
        "set_role_blocked_text": leader_blocked,
        "can_disband": leader_blocked.is_none(),
        "disband_blocked_text": leader_blocked,
        "can_leave": leave_blocked.is_none(),
        "leave_blocked_text": leave_blocked,
    })
}

/// One party's invitation, to `who` who holds it. It is from the leader, as `+party` has it.
fn invitation_row(w: &World, p: &Party, who: ObjId) -> Value {
    let accept_blocked = blocked(accept_gate(w, p, who));
    let decline_blocked = blocked(decline_gate(p, who));
    json!({
        "party": { "id": p.id, "name": p.name },
        "from": { "id": p.leader.to_string(), "name": name_of(w, p.leader) },
        "expires_utc": p.invitation_of(who).map(|i| i.expires_at),
        "can_accept": accept_blocked.is_none(),
        "accept_blocked_text": accept_blocked,
        "can_decline": decline_blocked.is_none(),
        "decline_blocked_text": decline_blocked,
    })
}

/// The line with which a command would refuse, or none.
fn blocked(gate: Result<(), CmdError>) -> Option<String> {
    gate.err().map(|refusal| refusal.to_string())
}

fn name_of(w: &World, who: ObjId) -> Option<&str> {
    w.get(who).map(|o| o.name.as_str())
}

// ---------------------------------------------------------------------------
// The hint
// ---------------------------------------------------------------------------

/// **Tell everybody whose answer this write changed** (`panel.changed`). `old` is the record before
/// it and none for a new party, `new` is the one that is in the store now.
///
/// A member reads the whole record, so any write of it is theirs. Somebody invited is told only
/// when their own row comes, goes or reads differently. How many parties a person is in decides
/// what they can accept anywhere, so somebody who joins or leaves one is told of both sections.
pub(crate) fn mark_changed(w: &mut World, old: Option<&Party>, new: &Party) {
    let Some(counts) = w.module_state::<Counts>().cloned() else {
        return;
    };
    let mut readers = BTreeSet::new();
    for p in old.into_iter().chain([new]) {
        readers.extend(p.members.iter().copied());
        readers.extend(p.invited.iter().map(|i| i.who));
    }
    for reader in readers {
        let was_in = old.is_some_and(|p| is_party_of(p, reader));
        let is_in = is_party_of(new, reader);
        let invitation = |p: &Party| is_inviting(p, reader).then(|| invitation_row(w, p, reader));
        let invitation_changed = was_in != is_in || old.and_then(invitation) != invitation(new);
        if was_in || is_in {
            counts.parties.mark(w, reader);
        }
        if invitation_changed {
            counts.invitations.mark(w, reader);
        }
    }
}

// ---------------------------------------------------------------------------
// The wire, as `port_feed_wire.rs` has it
// ---------------------------------------------------------------------------

/// The one shape of a list that can be cut: at most [`LIST_CAP`] rows, how many there are, and
/// whether rows are missing.
fn capped<'a>(
    items: impl Iterator<Item = &'a Party>,
    row: impl FnMut(&'a Party) -> Value,
) -> Value {
    let items: Vec<&Party> = items.collect();
    let total = items.len();
    let rows: Vec<Value> = items.into_iter().take(LIST_CAP).map(row).collect();
    json!({ "total": total, "truncated": rows.len() < total, "rows": rows })
}

fn encoded_len(v: &Value) -> usize {
    serde_json::to_vec(v).map_or(usize::MAX, |bytes| bytes.len())
}

/// Cut the longest list from its end, then the next longest, until `data` fits. False when nothing
/// is left to cut. The full rosters of sixteen parties do not fit when every name is as long as a
/// name can be.
fn fit_frame(data: &mut Value) -> bool {
    while encoded_len(data) > MAX_FRAME_BYTES {
        let longest = SECTIONS
            .into_iter()
            .max_by_key(|name| data.get(name).map_or(0, |list| encoded_len(&list["rows"])));
        let Some(list) = longest.and_then(|name| data.get_mut(name)) else {
            return false;
        };
        let cut = list.get_mut("rows").and_then(Value::as_array_mut);
        if cut.and_then(Vec::pop).is_none() {
            return false;
        }
        list["truncated"] = json!(true);
    }
    true
}
