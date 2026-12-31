//! The `envelopes` section of `port.network`: orders and reports.

use std::cell::LazyCell;
use std::cmp::Reverse;
use std::collections::BTreeSet;

use mush_core::{ObjId, TransportRefusal, World};
use mush_propagation::admission::{self, Producer};
use mush_propagation::record::DispatchKind;
use mush_propagation::{
    Envelope, EnvelopeState, PropagationStore, acknowledgeable, attribution, sender_view,
    standing_orders,
};
use mush_proto::PLAYER_TEXT_TAG;
use serde_json::{Value, json};

use crate::port_feed_wire::{capped, merged};

/// Maximum envelopes returned in one frame.
const MAX_ENVELOPES: usize = 32;

/// One party of an envelope as `actor` may know them: both halves or neither.
fn party_as_seen(w: &World, actor: ObjId, party: ObjId) -> (Option<String>, Option<String>) {
    match attribution(w, actor, party) {
        Some(name) => (Some(party.to_string()), Some(name)),
        None => (None, None),
    }
}

/// Project one envelope for `actor` while strictly honoring light-speed causality.
///
/// - Recipients never see `Queued` or `Transmitted` envelopes before delivery.
/// - Senders get [`sender_view`], which `+orders` prints as well.
///
/// `standing` are the orders the reader is under. The row's rank in the list comes with it: those
/// first, then what is live, then what is finished.
fn project_envelope_for_actor(
    w: &World,
    store: &PropagationStore,
    actor: ObjId,
    is_staff: bool,
    env: &Envelope,
    include_terminal: bool,
    standing: &BTreeSet<u64>,
) -> Option<(u8, Value)> {
    // Mail, channel and field traffic belongs to other surfaces, and `+orders`
    // skips it by this same test: a channel line is one envelope for each
    // listener, so its rows would name who can hear the channel.
    if env.dispatch_ref().is_some() {
        return None;
    }
    let kind = match env.kind() {
        DispatchKind::Order => "order",
        DispatchKind::Report => "report",
        // An acknowledgement shows as the state of the order it answers.
        DispatchKind::Acknowledgement
        | DispatchKind::Mail
        | DispatchKind::Channel
        | DispatchKind::Detachment
        | DispatchKind::DetachmentReply => return None,
    };

    let stands = standing.contains(&env.id());
    let (direction, visible_state, advanced_ic, is_terminal) = if env.issuer() == actor {
        let view = sender_view(store, env, &w.world_ic_now());
        let label = match view.state {
            EnvelopeState::Queued => "queued",
            EnvelopeState::Acknowledged => "acknowledged",
            EnvelopeState::Expired => "expired",
            EnvelopeState::Transmitted | EnvelopeState::Delivered | EnvelopeState::Superseded => {
                "transmitted"
            }
        };
        ("outgoing", label, view.since_ic, view.state.is_terminal())
    } else if env.recipient() == actor {
        match env.state() {
            EnvelopeState::Delivered => ("incoming", "delivered", Some(env.advanced().at), false),
            // The stored time is when the acknowledgement reached the sender,
            // which is as far away as the order was. `+orders` prints no time.
            // The recipient is under the order until a newer one replaces it or it reaches
            // `ENVELOPE_TTL_SECS`, when the delivery pass takes it out of the book (B-516).
            EnvelopeState::Acknowledged => ("incoming", "acknowledged", None, !stands),
            // An order is replaced where it was delivered, so its recipient was there.
            EnvelopeState::Superseded => ("incoming", "superseded", Some(env.advanced().at), true),
            // Causality gate: recipient cannot learn of in-flight, queued, or
            // expired envelopes before delivery.
            EnvelopeState::Queued | EnvelopeState::Transmitted | EnvelopeState::Expired => {
                return None;
            }
        }
    } else {
        return None;
    };

    if is_terminal && !include_terminal {
        return None;
    }

    let (issuer_id, issuer_name) = party_as_seen(w, actor, env.issuer());
    // The gate asks where the two stand now, so for a sender the answer would change
    // whenever the recipient walks in or out.
    let (recipient_id, recipient_name) = if is_staff || env.recipient() == actor {
        party_as_seen(w, actor, env.recipient())
    } else {
        (None, None)
    };
    let row = json!({
        "id": env.id(),
        "kind": kind,
        "direction": direction,
        "state": visible_state,
        "issuer_id": issuer_id,
        "issuer_name": issuer_name,
        "recipient_id": recipient_id,
        "recipient_name": recipient_name,
        "revision": env.revision(),
        "issued_ic": env.issued().at,
        "advanced_ic": advanced_ic,
        "is_terminal": is_terminal,
        // A sender is not told what became of an order at the far end.
        "standing": (direction == "incoming").then_some(stands),
        // The key is `mush_proto`'s word for text that another person wrote.
        (PLAYER_TEXT_TAG): (kind == "order").then(|| env.payload()),
        "contact": env.shares().map(|contact| contact.to_hex()),
    });
    let rank = match (stands, is_terminal) {
        (true, _) => 0,
        (false, false) => 1,
        (false, true) => 2,
    };
    Some((rank, row))
}

/// The orders and reports the reader may see: the orders they are under, then what is live, then what
/// is finished, the newest first.
pub(super) fn build_envelopes_json(
    w: &World,
    actor: ObjId,
    is_staff: bool,
    include_terminal: bool,
) -> Value {
    let Some(store) = w.module_state::<PropagationStore>() else {
        return capped(Vec::new(), MAX_ENVELOPES, |row: Value| row);
    };
    let standing: BTreeSet<u64> = standing_orders(store, actor)
        .into_iter()
        .map(Envelope::id)
        .collect();
    let mut seen: Vec<(u8, u64, Value)> = store
        .envelopes()
        .filter_map(|env| {
            let (rank, row) = project_envelope_for_actor(
                w,
                store,
                actor,
                is_staff,
                env,
                include_terminal,
                &standing,
            )?;
            Some((rank, env.id(), row))
        })
        .collect();
    seen.sort_by_key(|(rank, id, _)| (*rank, Reverse(*id)));
    // Whether the reader can send one acknowledgement more is the same for every row.
    let unsent = LazyCell::new(|| {
        let refused = admission::check(w, actor, None, Producer::Control, 1).err();
        refused.map(TransportRefusal::message)
    });
    capped(seen, MAX_ENVELOPES, |(_, id, row)| {
        let blocked = match acknowledgeable(store, actor, id) {
            Ok(_) => unsent.map(str::to_owned),
            Err(refusal) => Some(refusal),
        };
        let gate = json!({
            "can_acknowledge": blocked.is_none(),
            "acknowledge_blocked_text": blocked,
        });
        merged(row, gate)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{ObjKind, Powers};

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows as rows_of};
    use crate::port_network_feed::tests::{TestResult, enabled_world, every};
    use crate::port_network_feed::{
        PORT_NETWORK_FEED, PortNetworkParams, build_port_network_frame,
    };

    #[test]
    fn enforces_light_speed_causality_on_envelope_projections() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let stamp = tw.engine().world.world_ic_now();

        let in_flight =
            Envelope::issue(1, alice, bob, "Hold position".to_owned(), 1, stamp.clone())?
                .in_state(EnvelopeState::Transmitted, stamp.clone());
        let delivered = Envelope::issue(
            2,
            alice,
            bob,
            "Proceed to Ceres".to_owned(),
            1,
            stamp.clone(),
        )?
        .in_state(EnvelopeState::Delivered, stamp);
        if let Some(prop) = tw.world_mut().module_state_mut::<PropagationStore>() {
            prop.put_envelope(in_flight)?;
            prop.put_envelope(delivered)?;
        }

        let w = &tw.engine().world;
        // Bob (recipient) sees ONLY the delivered envelope (#2), NEVER in-flight (#1).
        let bob_frame = build_port_network_frame(None, w, bob, &every());
        let bob_envs = bob_frame["envelopes"]["rows"]
            .as_array()
            .ok_or("missing bob envelopes")?;
        check_eq!(bob_envs.len(), 1);
        check_eq!(bob_envs[0]["id"], json!(2));
        check_eq!(bob_envs[0]["direction"], json!("incoming"));
        check_eq!(bob_envs[0]["state"], json!("delivered"));

        // Alice (issuer) sees both #1 and #2 as "transmitted" (NEVER "delivered" before ACK).
        let alice_frame = build_port_network_frame(None, w, alice, &every());
        let alice_envs = alice_frame["envelopes"]["rows"]
            .as_array()
            .ok_or("missing alice envelopes")?;
        check_eq!(alice_envs.len(), 2);
        check_eq!(alice_envs[0]["state"], json!("transmitted"));
        check_eq!(alice_envs[1]["state"], json!("transmitted"));
        Ok(())
    }

    /// `who`'s envelope rows, finished ones included when `all`.
    fn rows(tw: &mut mush_testkit::TestWorld, who: ObjId, all: bool) -> Vec<Value> {
        let params = PortNetworkParams {
            include_terminal_envelopes: Some(all),
            ..every()
        };
        let frame = build_port_network_frame(None, &tw.engine().world, who, &params);
        frame["envelopes"]["rows"]
            .as_array()
            .cloned()
            .unwrap_or_default()
    }

    fn put(tw: &mut mush_testkit::TestWorld, envelope: Envelope) -> TestResult {
        tw.world_mut()
            .module_state_mut::<PropagationStore>()
            .ok_or("propagation is composed")?
            .put_envelope(envelope)?;
        Ok(())
    }

    /// B-482: whatever becomes of an order at the far end, the sender's whole row
    /// stays as it was, and it stays in the default list. That covers where the
    /// recipient stands: a row that named them only while they share a room would
    /// tell of a hidden visitor.
    #[test]
    fn a_senders_row_does_not_change_until_an_acknowledgement_or_the_time_limit() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let mut later = sent.clone();
        later.at += 500;
        let deck = tw
            .world_mut()
            .create(ObjKind::Room, "Deck", ObjId(1), None)?;
        let hold = tw
            .world_mut()
            .create(ObjKind::Room, "Hold", ObjId(1), None)?;
        for who in [alice, bob] {
            tw.run(ObjId(1), &format!("@teleport {who}={deck}"));
        }
        let order = Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?;

        // An order that has not left yet reads the same when it ends early.
        put(&mut tw, order.clone())?;
        let waiting = rows(&mut tw, alice, false);
        check_eq!(waiting[0]["state"], json!("queued"));
        put(
            &mut tw,
            order.in_state(EnvelopeState::Expired, later.clone()),
        )?;
        check_eq!(rows(&mut tw, alice, false), waiting);
        check_eq!(rows(&mut tw, alice, true), waiting);

        let flying = order.relayed(ObjId(1), sent.clone())?;
        put(&mut tw, flying.clone())?;
        let before = rows(&mut tw, alice, false);
        check_eq!(before.len(), 1);
        check_eq!(before[0]["state"], json!("transmitted"));
        check!(before[0]["advanced_ic"].is_null(), "{before:?}");

        check!(before[0]["recipient_name"].is_null(), "{before:?}");
        check!(before[0]["recipient_id"].is_null(), "{before:?}");
        for room in [hold, deck] {
            tw.run(ObjId(1), &format!("@teleport {bob}={room}"));
            check_eq!(
                rows(&mut tw, alice, false),
                before,
                "a move to {room} shows"
            );
        }

        for (what, fate) in [
            ("a relay hop", flying.relayed(ObjId(1), later.clone())?),
            (
                "the arrival",
                flying.in_state(EnvelopeState::Delivered, later.clone()),
            ),
            (
                "a supersession",
                flying.in_state(EnvelopeState::Superseded, later.clone()),
            ),
            (
                "an early expiry",
                flying.in_state(EnvelopeState::Expired, later.clone()),
            ),
        ] {
            put(&mut tw, fate)?;
            check_eq!(rows(&mut tw, alice, false), before, "{what} shows");
            check_eq!(rows(&mut tw, alice, true), before, "{what} shows");
        }

        // Past the time limit the row is finished, dated by the limit itself and
        // not by the moment the order really ended.
        let ttl = mush_propagation::ENVELOPE_TTL_SECS;
        let old = mush_core::ClockStamp {
            at: sent.at - ttl,
            ..sent.clone()
        };
        put(
            &mut tw,
            Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, old)?
                .in_state(EnvelopeState::Superseded, sent.clone()),
        )?;
        check!(rows(&mut tw, alice, false).is_empty());
        let finished = rows(&mut tw, alice, true);
        check_eq!(finished[0]["state"], json!("expired"));
        check_eq!(finished[0]["advanced_ic"], json!(sent.at));
        check_eq!(finished[0]["is_terminal"], json!(true));
        Ok(())
    }

    /// B-482: a newer order does not take back an acknowledgement the sender has
    /// already received. The recipient is not told when it arrived there.
    #[test]
    fn an_acknowledged_order_stays_acknowledged_when_a_newer_one_replaces_it() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let at = |plus: i64| mush_core::ClockStamp {
            at: sent.at + plus,
            ..sent.clone()
        };
        let order = Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?;
        put(
            &mut tw,
            Envelope::acknowledge(2, &order, at(300))?.in_state(EnvelopeState::Delivered, at(600)),
        )?;
        put(
            &mut tw,
            order.in_state(EnvelopeState::Acknowledged, at(600)),
        )?;
        let before = rows(&mut tw, alice, true);
        check_eq!(before.len(), 1);
        check_eq!(before[0]["state"], json!("acknowledged"));
        check_eq!(before[0]["advanced_ic"], json!(sent.at + 600));
        let received = rows(&mut tw, bob, true);
        check_eq!(received[0]["state"], json!("acknowledged"));
        check!(received[0]["advanced_ic"].is_null(), "{received:?}");

        put(&mut tw, order.in_state(EnvelopeState::Superseded, at(900)))?;
        check_eq!(rows(&mut tw, alice, true), before);
        Ok(())
    }

    /// B-483 and B-515: a channel line is one envelope for each listener. None is
    /// listed, none pushes an order off the list, and a cut list says so.
    #[test]
    fn mail_and_channel_copies_are_not_orders() -> TestResult {
        use mush_propagation::dispatch::DispatchRef;
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        for id in 1..=2 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?,
            )?;
        }
        for id in 3..=50 {
            let (kind, key) = if id % 2 == 0 {
                (DispatchKind::Channel, format!("comsys:{id}"))
            } else {
                (DispatchKind::Mail, format!("mail:{id}"))
            };
            let copy = DispatchRef {
                version: 1,
                key,
                bytes: 10,
                origin: None,
                fallback: None,
            };
            put(
                &mut tw,
                Envelope::dispatch(id, alice, bob, kind, copy, sent.clone())?
                    .in_state(EnvelopeState::Delivered, sent.clone()),
            )?;
        }
        let sender = rows(&mut tw, alice, true);
        let ids: Vec<&Value> = sender.iter().map(|row| &row["id"]).collect();
        check_eq!(ids, [&json!(2), &json!(1)]);
        check_eq!(sender[0]["kind"], json!("order"));
        check!(rows(&mut tw, bob, true).is_empty());

        for id in 51..=90 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?,
            )?;
        }
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check_eq!(rows_of(&frame["envelopes"])?.len(), MAX_ENVELOPES);
        check_eq!(frame["envelopes"]["rows"][0]["id"], json!(90));
        check_eq!(frame["envelopes"]["total"], json!(42));
        check_eq!(frame["envelopes"]["truncated"], json!(true));

        // Finished ones, though newer, take no live one's place.
        for id in 91..=130 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?
                    .in_state(EnvelopeState::Acknowledged, sent.clone()),
            )?;
        }
        let listed = rows(&mut tw, alice, true);
        check_eq!(listed.len(), 32);
        check_eq!(listed[0]["id"], json!(90));
        Ok(())
    }

    /// B-516 and B-518: `+orders` prints every standing order whatever else there is, so a cut list
    /// keeps them. A report has the contact it hands over, and no words of anybody's.
    #[test]
    fn the_orders_a_reader_is_under_come_first() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let contact = mush_core::ContactId::from_bytes([0xd1; 16]);
        let order = |id, from, to, text: &str, revision| {
            Envelope::issue(id, from, to, text.to_owned(), revision, sent.clone())
        };
        put(
            &mut tw,
            order(1, alice, bob, "Hold", 1)?.in_state(EnvelopeState::Superseded, sent.clone()),
        )?;
        put(
            &mut tw,
            order(2, alice, bob, "Load", 2)?.in_state(EnvelopeState::Acknowledged, sent.clone()),
        )?;
        put(
            &mut tw,
            Envelope::report(3, alice, bob, contact, 1, sent.clone())?
                .in_state(EnvelopeState::Delivered, sent.clone()),
        )?;
        let shown = |row: &Value| {
            json!([
                row["id"],
                row["standing"],
                row["is_terminal"],
                row[PLAYER_TEXT_TAG],
                row["contact"]
            ])
        };
        let hex = contact.to_hex();
        let received = rows(&mut tw, bob, true);
        check_eq!(
            received.iter().map(shown).collect::<Vec<_>>(),
            [
                json!([2, true, false, "Load", null]),
                json!([3, false, false, null, hex]),
                json!([1, false, true, "Hold", null]),
            ]
        );
        check_eq!(received[2]["state"], json!("superseded"));
        for id in 4..=60 {
            put(&mut tw, order(id, bob, alice, "Wait", 1)?)?;
        }
        let args = json!({ "include_terminal_envelopes": true });
        let frame = pull(&mut tw, bob, PORT_NETWORK_FEED, args).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows_of(&frame["envelopes"])?;
        check_eq!(list.len(), MAX_ENVELOPES);
        check_eq!(list[0]["id"], json!(2));
        // What Bob sent: his own words, and nothing on what became of them.
        check_eq!(shown(&list[1]), json!([60, null, false, "Wait", null]));
        Ok(())
    }

    /// Every `can_acknowledge` is the answer of `+orders/ack`, and the text beside it is the line with
    /// which that refuses, to the sender too. An order that the reader has answered cannot be answered
    /// again while the answer is on its way.
    #[test]
    fn what_a_reader_can_acknowledge_is_what_the_command_takes() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let order = |id| Envelope::issue(id, alice, bob, format!("Hold {id}"), 1, sent.clone());
        // The store numbers the answers from 1, so the orders have higher numbers.
        for (id, state) in [
            (11, EnvelopeState::Delivered),
            (12, EnvelopeState::Superseded),
            (13, EnvelopeState::Acknowledged),
            (14, EnvelopeState::Transmitted),
        ] {
            put(&mut tw, order(id)?.in_state(state, sent.clone()))?;
        }
        let contact = mush_core::ContactId::from_bytes([0xd1; 16]);
        put(
            &mut tw,
            Envelope::report(15, alice, bob, contact, 1, sent.clone())?
                .in_state(EnvelopeState::Delivered, sent.clone()),
        )?;
        let gates = |tw: &mut mush_testkit::TestWorld, who| {
            let mut gates = Vec::new();
            for row in rows(tw, who, true) {
                let id = row["id"].as_u64().ok_or("an id")?;
                let can = row["can_acknowledge"].as_bool().ok_or("a gate")?;
                let blocked = row["acknowledge_blocked_text"].as_str().map(str::to_owned);
                if can != blocked.is_none() {
                    return Err(format!("a gate and its reason: {row}"));
                }
                gates.push((id, blocked));
            }
            gates.sort();
            Ok(gates)
        };
        // The refusals first, because an answer that is taken changes the world.
        let held = |tw: &mut mush_testkit::TestWorld, who| -> Result<Vec<u64>, String> {
            let mut open = Vec::new();
            for (id, blocked) in gates(tw, who)? {
                let Some(blocked) = blocked else {
                    open.push(id);
                    continue;
                };
                let before = rows(tw, who, true);
                let events = tw.run(who, &format!("+orders/ack {id}"));
                let said = tw.seen_by(&events, who).join("\n");
                if said != blocked || rows(tw, who, true) != before {
                    return Err(format!("#{id}: {blocked} and not {said}"));
                }
            }
            Ok(open)
        };
        check_eq!(held(&mut tw, alice)?, Vec::<u64>::new());
        check_eq!(held(&mut tw, bob)?, [11, 15]);
        for id in [11, 15] {
            let events = tw.run(bob, &format!("+orders/ack {id}"));
            let said = tw.seen_by(&events, bob).join("\n");
            check!(said.contains("Acknowledgement queued"), "{said}");
        }
        check_eq!(held(&mut tw, bob)?, Vec::<u64>::new());
        let answered = gates(&mut tw, bob)?;
        let first = answered.first().and_then(|(_, line)| line.as_deref());
        check!(
            first.is_some_and(|line| line.starts_with("Already acknowledged")),
            "{first:?}"
        );

        // With his allowance used up he can answer none.
        for id in 100..116 {
            put(
                &mut tw,
                Envelope::acknowledge(id, &order(id + 100)?, sent.clone())?,
            )?;
        }
        put(
            &mut tw,
            order(30)?.in_state(EnvelopeState::Delivered, sent.clone()),
        )?;
        let answer = gates(&mut tw, bob)?;
        let full = mush_core::TransportRefusal::Principal.message();
        check!(answer.contains(&(30, Some(full.to_owned()))), "{answer:?}");
        check_eq!(held(&mut tw, bob)?, Vec::<u64>::new());
        Ok(())
    }

    /// B-517: the feed names a sender exactly when `+orders` does.
    #[test]
    fn a_sender_the_recipient_cannot_address_is_not_named() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let deck = tw
            .world_mut()
            .create(ObjKind::Room, "Deck", ObjId(1), None)?;
        let hold = tw
            .world_mut()
            .create(ObjKind::Room, "Hold", ObjId(1), None)?;
        for who in [alice, bob] {
            tw.run(ObjId(1), &format!("@teleport {who}={deck}"));
        }
        let sent = tw.engine().world.world_ic_now();
        put(
            &mut tw,
            Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?
                .in_state(EnvelopeState::Delivered, sent),
        )?;
        let near = rows(&mut tw, bob, false);
        check_eq!(near[0]["issuer_name"], json!("Alice"));
        check_eq!(near[0]["issuer_id"], json!(alice.to_string()));

        tw.run(ObjId(1), &format!("@teleport {alice}={hold}"));
        let events = tw.run(bob, "+orders");
        let printed = tw.seen_by(&events, bob).join("\n");
        check!(printed.contains("an unidentified sender"), "{printed}");
        let apart = rows(&mut tw, bob, false);
        check_eq!(apart.len(), 1);
        check!(apart[0]["issuer_name"].is_null(), "{apart:?}");
        check!(apart[0]["issuer_id"].is_null(), "{apart:?}");
        check_eq!(apart[0]["recipient_name"], json!("Bob"));
        // `+orders` names no recipient. Staff can look it up, so they are told.
        let sender = rows(&mut tw, alice, false);
        check!(sender[0]["recipient_name"].is_null(), "{sender:?}");
        if let Some(obj) = tw.world_mut().get_mut(alice) {
            obj.powers.insert(Powers::SIM_ADMIN);
        }
        let sender = rows(&mut tw, alice, false);
        check_eq!(sender[0]["recipient_name"], json!("Bob"));
        check_eq!(sender[0]["recipient_id"], json!(bob.to_string()));
        Ok(())
    }
}
