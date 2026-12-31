//! **The `party` feed** (doc 53c §3.10, unit CL.27): the reader's parties, the invitations they
//! hold, and what `+party` would let them do with each.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps.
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

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::panel_wire::{FeedFrame, Sections, capped, decode_closed_params, panel_reply};
use mush_core::{
    CmdError, HookReadContext, ObjId, OfferBody, OfferEnd, OfferVerb, PanelOffer,
    PanelSectionHandle, QueryHandler, World,
};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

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

/// The counts behind `panel.changed`, one for each section. A state slot of its own, because boot
/// replaces the [`PartyStore`] whole.
#[derive(Clone, Debug)]
struct Counts {
    parties: PanelSectionHandle,
    invitations: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct PartyParams {
    #[serde(default)]
    sections: Sections,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        parties: reg.panel_section("party/parties")?,
        invitations: reg.panel_section("party/invitations")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(PARTY_FEED)?);
    reg.query_handler(PARTY_FEED, Arc::new(PartyQuery))?;
    reg.panel_offers(invitations_held);
    reg.state(counts);
    Ok(())
}

struct PartyQuery;

impl QueryHandler for PartyQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid party query.";
        let PartyParams { sections } = decode_closed_params(w, actor, params, BAD_QUERY)?;
        sections.check(&SECTIONS, BAD_QUERY)?;
        let store = w
            .module_state::<PartyStore>()
            .ok_or_else(|| RichText::plain("The party system is not running."))?;
        let mut frame = FeedFrame::open(w, actor, PARTY_FEED, SCHEMA_VERSION, &sections);
        let create_blocked = blocked(create_gate(store, actor));
        frame.put("can_create", json!(create_blocked.is_none()));
        frame.put("create_blocked_text", json!(create_blocked));
        frame.section(PARTIES, || parties(w, store, actor));
        frame.section(INVITATIONS, || invitations(w, store, actor));
        let mut data = frame.finish();
        // The page for client authors says that this feed does not send it.
        if let Some(header) = data.as_object_mut() {
            header.remove("started_utc");
        }
        panel_reply(PARTY_FEED, params, data, "Party payload too large.")
    }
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
    let mine = store.live_parties().filter(|p| is_party_of(p, who));
    capped(mine.collect(), LIST_CAP, |p| party_row(w, p, who))
}

fn invitations(w: &World, store: &PartyStore, who: ObjId) -> Value {
    let inviting = store.live_parties().filter(|p| is_inviting(p, who));
    capped(inviting.collect(), LIST_CAP, |p| invitation_row(w, p, who))
}

/// The invitations of `who`, for `panel.offers`: each points at its row here.
fn invitations_held(hook: &HookReadContext<'_>, who: ObjId) -> Vec<PanelOffer> {
    let store = hook.world().module_state::<PartyStore>();
    let inviting = store.into_iter().flat_map(PartyStore::live_parties);
    let held = inviting.filter_map(|p| Some((p, p.invitation_of(who)?)));
    held.map(|(p, invitation)| PanelOffer {
        verb: OfferVerb::JoinParty,
        key: format!("{}.{}", p.id, invitation.expires_at),
        command: format!("+party/accept {}", p.id),
        ends: Some(OfferEnd::Utc(invitation.expires_at)),
        body: OfferBody::Row {
            feed: PARTY_FEED,
            section: Some(INVITATIONS),
            params: json!({}),
            list: INVITATIONS,
            row: json!({ "party.id": p.id }),
        },
    })
    .collect()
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
