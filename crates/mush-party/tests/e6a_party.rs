//! E6a acceptance (08f §3.6, the **Party:** line): create/invite/accept/decline/
//! leave/kick/disband; the size and invite caps; idle expiry; `Locked` refuses every
//! membership change; a substitution needs the amendment and returns `Forming`;
//! reboot at every status.
//!
//! The rhythms here are the ones the axis is verified on:
//!
//! - **nothing is asserted from the message alone.** Every refusal is checked against
//!   the record — roster, status, revision — not just against the line.
//! - **existence hiding is a text equality.** A party the actor may not view answers
//!   exactly `"No such party."`, the same as one that does not exist.
//! - **fold and reboot.** Every status round-trips through the real persisted
//!   documents, and a document that breaks an invariant is dropped without taking the
//!   boot with it.
//! - **the seams are the ruleset's.** `lock`/`release`/`unlock` are called the way
//!   `ruleset-shadowrun` will call them — straight, with a `Ctx`, no command in
//!   between — and their persistence ops are folded in with the commands'.
//!
//! Everything runs through the real `Engine` via `TestWorld`, like `e4b1`/`e4b2`.

use std::collections::{BTreeSet, HashMap};

use mush_core::module::ModuleBootData;
use mush_core::{
    Audience, Ctx, Deferred, Effects, GOD, Inbound, ModuleOp, ModuleWrite, ObjId, ObjKind, Outbox,
    ParsedArgs, SwitchSet, WorldEvent,
};
use mush_party::{
    ContractRef, DisbandCause, Invitation, LIST_CAP, MAX_PARTIES_PER_LEADER, MAX_PARTY_INVITES,
    MAX_PARTY_SIZE, NO_SUCH_PARTY, NS, PARTY_IDLE_TTL, Party, PartyError, PartyId, PartyModule,
    PartyStatus, PartyStore,
};
use mush_proto::OutputEvent;
use mush_testkit::{TestWorld, text_of};
use serde_json::{Value, json};
use smol_str::SmolStr;

// ---- rig ------------------------------------------------------------------

fn boot() -> TestWorld {
    TestWorld::with_modules(vec![Box::new(PartyModule::new())])
}

fn texts(events: &[(Audience, OutputEvent)]) -> String {
    events
        .iter()
        .map(|(_, e)| text_of(e))
        .collect::<Vec<_>>()
        .join("\n")
}

fn has_error(events: &[(Audience, OutputEvent)]) -> bool {
    events.iter().any(|(_, e)| {
        matches!(e, OutputEvent::Sys(rt) if rt.spans().iter().any(|sp| sp.tag.as_deref() == Some("error")))
    })
}

fn ok(tw: &mut TestWorld, actor: ObjId, line: &str) -> String {
    let ev = tw.run(actor, line);
    assert!(!has_error(&ev), "`{line}` was refused: {}", texts(&ev));
    texts(&ev)
}

fn err(tw: &mut TestWorld, actor: ObjId, line: &str) -> String {
    let ev = tw.run(actor, line);
    assert!(
        has_error(&ev),
        "`{line}` should have been refused, got: {}",
        texts(&ev)
    );
    texts(&ev)
}

/// A refusal that must be indistinguishable from "there is no such party".
fn hidden(tw: &mut TestWorld, actor: ObjId, line: &str) {
    let t = err(tw, actor, line);
    assert!(
        t.contains(NO_SUCH_PARTY),
        "`{line}` must hide behind {NO_SUCH_PARTY:?}, got: {t}"
    );
}

fn store(tw: &TestWorld) -> &PartyStore {
    tw.world()
        .module_state::<PartyStore>()
        .expect("party store slot")
}

fn party(tw: &TestWorld, id: PartyId) -> Party {
    store(tw).party(id).expect("party exists").clone()
}

fn status(tw: &TestWorld, id: PartyId) -> PartyStatus {
    party(tw, id).status
}

fn members(tw: &TestWorld, id: PartyId) -> Vec<ObjId> {
    party(tw, id).members
}

/// The persisted namespace, folded exactly as the world task folds a `WriteBatch`.
#[derive(Default)]
struct Persisted(Vec<(SmolStr, serde_json::Value)>);

impl Persisted {
    fn apply(&mut self, ops: Vec<ModuleOp>) {
        for op in ops {
            if op.ns != NS {
                continue;
            }
            match op.op {
                ModuleWrite::JsonSet { key, value } => {
                    self.0.retain(|(k, _)| *k != key);
                    self.0.push((key, value));
                }
                ModuleWrite::Del { key } => self.0.retain(|(k, _)| *k != key),
                ModuleWrite::StreamAppend { .. } => {}
            }
        }
    }

    /// Fold everything the engine has queued since the last call.
    fn sync(&mut self, tw: &mut TestWorld) {
        let ops = tw.take_module_ops();
        self.apply(ops);
    }

    fn kv(&self) -> Vec<(SmolStr, serde_json::Value)> {
        self.0.clone()
    }
}

/// Run one closure against a real `Ctx`, the way the ruleset calls the seams, and
/// hand back what it deferred so the caller can fold it.
fn with_ctx<T>(tw: &mut TestWorld, f: impl FnOnce(&mut Ctx<'_>) -> T) -> (T, Vec<ModuleOp>) {
    let engine = tw.engine_mut();
    let mut out = Outbox::new();
    let mut ctx = Ctx {
        w: &mut engine.world,
        actor: GOD,
        switches: SwitchSet::default(),
        args: ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: None,
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    let r = f(&mut ctx);
    drop(ctx);
    let ops = out
        .take_deferred()
        .into_iter()
        .filter_map(|d| match d {
            Deferred::Persist(op) => Some(op),
            _ => None,
        })
        .collect();
    (r, ops)
}

fn lock_at(tw: &mut TestWorld, st: &mut Persisted, id: PartyId, by: u64) {
    st.sync(tw);
    let (r, ops) = with_ctx(tw, |ctx| mush_party::lock(ctx, id, ContractRef(by)));
    st.apply(ops);
    assert_eq!(r, Ok(()), "lock({id}) must be accepted");
}

fn release_at(tw: &mut TestWorld, st: &mut Persisted, id: PartyId, how: DisbandCause) {
    st.sync(tw);
    let (r, ops) = with_ctx(tw, |ctx| mush_party::release(ctx, id, how));
    st.apply(ops);
    assert_eq!(r, Ok(()), "release({id}) must be accepted");
}

fn unlock_at(tw: &mut TestWorld, st: &mut Persisted, id: PartyId) {
    st.sync(tw);
    let (r, ops) = with_ctx(tw, |ctx| mush_party::unlock(ctx, id));
    st.apply(ops);
    assert_eq!(r, Ok(()), "unlock({id}) must be accepted");
}

fn reboot(tw: &mut TestWorld, kv: Vec<(SmolStr, serde_json::Value)>) {
    tw.modules_loaded(HashMap::from([(
        SmolStr::new(NS),
        ModuleBootData {
            kv,
            streams: HashMap::new(),
            ..Default::default()
        },
    )]));
}

fn patch(kv: &mut [(SmolStr, serde_json::Value)], key: &str, f: impl Fn(&mut serde_json::Value)) {
    let mut seen = false;
    for (k, v) in kv.iter_mut() {
        if k == key {
            f(v);
            seen = true;
        }
    }
    assert!(seen, "no such persisted key to patch: {key}");
}

/// `n` connected players named `<prefix><i>`.
fn crowd(tw: &mut TestWorld, prefix: &str, n: usize) -> Vec<ObjId> {
    (0..n)
        .map(|i| tw.spawn_player(&format!("{prefix}{i}")))
        .collect()
}

/// A leader, a second member and an invitee on party 0, at wall time `now`.
struct Crew {
    ann: ObjId,
    bob: ObjId,
    cid: ObjId,
    outsider: ObjId,
    id: PartyId,
}

fn crew(tw: &mut TestWorld, now: i64) -> Crew {
    tw.set_now(now);
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");
    let cid = tw.spawn_player("Cid");
    let outsider = tw.spawn_player("Zed");
    ok(tw, ann, "+party/create Wrecking Crew");
    ok(tw, ann, "+party/invite Bob");
    ok(tw, bob, "+party/accept 0");
    ok(tw, ann, "+party/invite Cid");
    Crew {
        ann,
        bob,
        cid,
        outsider,
        id: PartyId(0),
    }
}

// ---------------------------------------------------------------------------
// 1. The verbs
// ---------------------------------------------------------------------------

/// §3.6: create / invite / accept work, and the record says so — not the message.
#[test]
fn create_invite_and_accept_build_a_roster() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    let p = party(&tw, c.id);
    assert_eq!(p.name, "Wrecking Crew");
    assert_eq!(p.leader, c.ann);
    assert_eq!(p.members, vec![c.ann, c.bob]);
    assert!(p.is_invited(c.cid), "Cid's invitation stands");
    assert!(!p.is_member(c.cid), "an invitation is not membership");
    assert_eq!(p.status, PartyStatus::Forming);
    assert_eq!(p.expires_at, 1_000 + PARTY_IDLE_TTL);
    assert_eq!(mush_party::parties_of(tw.world(), c.bob), vec![c.id]);
    assert_eq!(mush_party::parties_of(tw.world(), c.cid), Vec::new());
}

/// CL.0: a party's name may copy any line the game prints, and an invitation reaches a
/// player who asked for nothing. Every line that prints it marks it as a player's words.
#[test]
fn a_party_name_is_marked_as_player_text_on_every_line() {
    const NAME: &str = "fine #12 of 5.00 cr, due (+debts/pay 12)";
    let mut tw = boot();
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");
    for (actor, line) in [
        (ann, format!("+party/create {NAME}")),
        (ann, "+party/invite Bob".into()),
        (bob, "+party".into()),
        (bob, "+party/decline 0".into()),
        (ann, "+party/invite Bob".into()),
        (bob, "+party/accept 0".into()),
        (ann, "+party".into()),
        (ann, "+party 0".into()),
        (ann, "+party/kick Bob".into()),
        (ann, "+party/invite Bob".into()),
        (bob, "+party/accept 0".into()),
        (bob, "+party/leave".into()),
        (ann, "+party/invite Bob".into()),
        (bob, "+party/accept 0".into()),
        (ann, "+party/disband".into()),
    ] {
        let events = tw.run(actor, &line);
        assert!(!has_error(&events), "{line}: {}", texts(&events));
        let printed = texts(&events).matches(NAME).count();
        assert!(printed > 0, "{line} prints the name");
        assert_eq!(
            mush_testkit::player_text(&events),
            vec![NAME; printed],
            "{line}"
        );
    }
}

/// CL.0: a role label is the leader's words, on a line every member reads.
#[test]
fn a_role_label_is_marked_as_player_text_in_the_roster() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/role Bob=face");
    let events = tw.run(c.bob, "+party");
    assert_eq!(
        mush_testkit::player_text(&events),
        ["Wrecking Crew", "face]"]
    );
    assert!(
        texts(&events).contains(&format!("      Ann ({}), Bob ({}) [face]\n", c.ann, c.bob)),
        "{}",
        texts(&events)
    );
}

/// §3.6: decline consumes the invitation and touches nothing else; uninvite is the
/// leader's half of the same act.
#[test]
fn decline_and_uninvite_consume_only_the_invitation() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.cid, "+party/decline 0");
    let p = party(&tw, c.id);
    assert!(!p.is_invited(c.cid));
    assert_eq!(p.members, vec![c.ann, c.bob]);

    ok(&mut tw, c.ann, "+party/invite Cid");
    ok(&mut tw, c.ann, "+party/uninvite Cid");
    let p = party(&tw, c.id);
    assert!(!p.is_invited(c.cid));
    assert_eq!(p.members, vec![c.ann, c.bob]);
    // A second withdrawal is refused, and says so without hiding: Ann may view it.
    let t = err(&mut tw, c.ann, "+party/uninvite Cid");
    assert!(t.contains("not invited"), "{t}");
}

/// §3.6: kick removes a member, and never the leader — that is what `/disband` is
/// for. A non-leader cannot kick at all.
#[test]
fn kick_removes_a_member_and_never_the_leader() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    let t = err(&mut tw, c.ann, "+party/kick Ann");
    assert!(t.contains("+party/disband"), "{t}");

    // Bob leads nothing, so the leader-verb pool is empty and the refusal HIDES.
    hidden(&mut tw, c.bob, "+party/kick Ann");

    ok(&mut tw, c.ann, "+party/kick Bob");
    assert_eq!(members(&tw, c.id), vec![c.ann]);
    assert_eq!(mush_party::parties_of(tw.world(), c.bob), Vec::new());
}

/// §3.6: disband is terminal — every verb afterwards is refused, and the record is
/// kept as the account of who ran with whom.
#[test]
fn disband_is_terminal_and_keeps_the_record() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/disband");
    assert_eq!(
        status(&tw, c.id),
        PartyStatus::Disbanded {
            how: DisbandCause::Disbanded
        }
    );
    // The invitation went with it (a disbanded party holds none), so Cid can no
    // longer see it at all.
    assert!(party(&tw, c.id).invited.is_empty());
    hidden(&mut tw, c.cid, "+party/accept 0");
    // Ann is still a member, so she sees it — and every verb refuses.
    let t = err(&mut tw, c.ann, "+party/leave 0");
    assert!(t.contains("disbanded"), "{t}");
    // Named explicitly, because the leader-verb pool is empty once it is terminal:
    // the bare form would (correctly) hide instead.
    hidden(&mut tw, c.ann, "+party/invite Zed");
    let t = err(&mut tw, c.ann, "+party/invite 0 Zed");
    assert!(t.contains("disbanded"), "{t}");
    assert_eq!(members(&tw, c.id), vec![c.ann, c.bob], "the record is kept");
    assert_eq!(store(&tw).live_count(), 0);
}

/// §3.6: the last member leaving disbands `Empty`; a leaving leader hands the lead to
/// the next member in roster order.
#[test]
fn the_last_member_leaving_disbands_empty_and_a_leader_hands_on() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/role Bob=decker");
    ok(&mut tw, c.ann, "+party/leave");
    let p = party(&tw, c.id);
    assert_eq!(p.leader, c.bob, "the lead passed to the next member");
    assert_eq!(p.members, vec![c.bob]);
    assert!(p.is_forming());

    ok(&mut tw, c.bob, "+party/leave");
    let p = party(&tw, c.id);
    assert_eq!(
        p.status,
        PartyStatus::Disbanded {
            how: DisbandCause::Empty
        }
    );
    assert!(p.members.is_empty(), "Disbanded{{Empty}} has no roster");
    assert!(p.roles.is_empty(), "a leaving member takes their label");
    assert!(
        p.invited.is_empty(),
        "and a disbanded party holds no invites"
    );
}

/// A role is a **label**, and it counts as activity (the idle clock moves).
#[test]
fn a_role_labels_a_member_and_counts_as_activity() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    tw.set_now(2_000);
    ok(&mut tw, c.ann, "+party/role Bob=decker");
    let p = party(&tw, c.id);
    assert_eq!(p.role_of(c.bob).map(SmolStr::as_str), Some("decker"));
    assert_eq!(p.expires_at, 2_000 + PARTY_IDLE_TTL, "role is activity");

    ok(&mut tw, c.ann, "+party/role Bob=");
    assert!(
        party(&tw, c.id).role_of(c.bob).is_none(),
        "an empty value clears"
    );

    // A label on somebody who is not a member is refused, and an oversized one too.
    let t = err(&mut tw, c.ann, "+party/role Zed=face");
    assert!(t.contains("not in that party"), "{t}");
    let long = "x".repeat(mush_party::MAX_PARTY_ROLE_BYTES + 1);
    err(&mut tw, c.ann, &format!("+party/role Bob={long}"));
    assert!(party(&tw, c.id).role_of(c.bob).is_none());
}

// ---------------------------------------------------------------------------
// 2. Existence hiding
// ---------------------------------------------------------------------------

/// §3.6 / §3.4: a non-member, non-invitee, non-staff viewer gets `"No such party."`
/// for a party they were not invited to — identical to a party that never existed.
#[test]
fn a_non_viewer_cannot_tell_a_hidden_party_from_a_missing_one() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);

    hidden(&mut tw, c.outsider, "+party/accept 0");
    hidden(&mut tw, c.outsider, "+party/decline 0");
    hidden(&mut tw, c.outsider, "+party 0");
    hidden(&mut tw, c.outsider, "+party/leave 0");
    hidden(&mut tw, c.outsider, "+party/disband 0");
    // The party that does not exist answers with the very same words.
    hidden(&mut tw, c.outsider, "+party 99");
    hidden(&mut tw, c.ann, "+party 99");
    // A malformed id hides too — it must not be distinguishable from a real one.
    hidden(&mut tw, c.outsider, "+party/accept nonsense");

    assert!(!mush_party::may_view(tw.world(), c.outsider, c.id));
    assert!(mush_party::may_view(tw.world(), c.bob, c.id), "a member");
    assert!(mush_party::may_view(tw.world(), c.cid, c.id), "an invitee");
    assert!(mush_party::may_view(tw.world(), GOD, c.id), "staff");
    assert!(!mush_party::may_view(tw.world(), GOD, PartyId(99)));

    // Staff may LOOK and still may not join: viewing is not standing.
    let t = ok(&mut tw, GOD, "+party 0");
    assert!(t.contains("Wrecking Crew"), "{t}");
    let t = err(&mut tw, GOD, "+party/accept 0");
    assert!(t.contains("not invited"), "{t}");
}

// ---------------------------------------------------------------------------
// 3. Caps
// ---------------------------------------------------------------------------

/// §3.6: `MAX_PARTY_SIZE` refuses the ninth member.
#[test]
fn the_ninth_member_is_refused() {
    let mut tw = boot();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let guests = crowd(&mut tw, "Guest", MAX_PARTY_SIZE);
    ok(&mut tw, ann, "+party/create Overfull");
    for i in 0..MAX_PARTY_SIZE {
        ok(&mut tw, ann, &format!("+party/invite Guest{i}"));
    }
    // Leader + seven accepts = eight members, the cap exactly.
    for guest in guests.iter().take(MAX_PARTY_SIZE - 1) {
        ok(&mut tw, *guest, "+party/accept 0");
    }
    assert_eq!(members(&tw, PartyId(0)).len(), MAX_PARTY_SIZE);

    let ninth = guests[MAX_PARTY_SIZE - 1];
    let t = err(&mut tw, ninth, "+party/accept 0");
    assert!(t.contains("full"), "{t}");
    assert_eq!(members(&tw, PartyId(0)).len(), MAX_PARTY_SIZE);
    assert!(
        party(&tw, PartyId(0)).is_invited(ninth),
        "a refused accept consumes nothing"
    );
}

/// §3.6: `MAX_PARTY_INVITES` refuses the seventeenth invitation.
#[test]
fn the_seventeenth_invitation_is_refused() {
    let mut tw = boot();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let _guests = crowd(&mut tw, "Guest", MAX_PARTY_INVITES + 1);
    ok(&mut tw, ann, "+party/create Popular");
    for i in 0..MAX_PARTY_INVITES {
        ok(&mut tw, ann, &format!("+party/invite Guest{i}"));
    }
    assert_eq!(party(&tw, PartyId(0)).invited.len(), MAX_PARTY_INVITES);
    let t = err(
        &mut tw,
        ann,
        &format!("+party/invite Guest{MAX_PARTY_INVITES}"),
    );
    assert!(t.contains("invitations outstanding"), "{t}");
    assert_eq!(party(&tw, PartyId(0)).invited.len(), MAX_PARTY_INVITES);
}

/// `MAX_PARTIES_PER_LEADER` bounds `+party/create`, and a disbanded party frees its
/// slot (terminal records do not count against the live cap).
#[test]
fn a_leader_is_bounded_and_a_disband_frees_the_slot() {
    let mut tw = boot();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    for i in 0..MAX_PARTIES_PER_LEADER {
        ok(&mut tw, ann, &format!("+party/create Crew{i}"));
    }
    let t = err(&mut tw, ann, "+party/create One Too Many");
    assert!(t.contains("Disband one first"), "{t}");
    assert_eq!(store(&tw).live_count(), MAX_PARTIES_PER_LEADER);

    ok(&mut tw, ann, "+party/disband 0");
    ok(&mut tw, ann, "+party/create One More");
    assert_eq!(store(&tw).live_count(), MAX_PARTIES_PER_LEADER);
    assert_eq!(store(&tw).parties().count(), MAX_PARTIES_PER_LEADER + 1);
}

// ---------------------------------------------------------------------------
// 4. Idle expiry
// ---------------------------------------------------------------------------

/// §3.6: idle expiry disbands a `Forming` party past `expires_at`, and a membership
/// change refreshes the clock.
#[test]
fn idle_expiry_disbands_a_forming_party_and_activity_refreshes_it() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/create Second Crew");
    let stale = PartyId(1);

    // Party 0 sees activity just before its deadline; party 1 does not.
    let late = 1_000 + PARTY_IDLE_TTL - 10;
    tw.set_now(late);
    ok(&mut tw, c.ann, "+party/role 0 Bob=face");
    assert_eq!(party(&tw, c.id).expires_at, late + PARTY_IDLE_TTL);

    let after = 1_000 + PARTY_IDLE_TTL + 1;
    tw.set_now(after);
    tw.fire_due(after.saturating_mul(1_000));

    assert_eq!(status(&tw, c.id), PartyStatus::Forming, "activity saved it");
    assert_eq!(
        status(&tw, stale),
        PartyStatus::Disbanded {
            how: DisbandCause::Expired
        }
    );
    assert_eq!(store(&tw).live_count(), 1);
}

/// A lapsed **invitation** is pruned by the same fire, and pruning is housekeeping —
/// it does not refresh the party's own idle clock.
#[test]
fn the_tick_prunes_lapsed_invitations_without_calling_it_activity() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    // Cid was invited at t=1000, so his invitation lapses at 1000 + TTL. Keep the
    // party itself alive past that point with a later membership change.
    let late = 1_000 + PARTY_IDLE_TTL - 10;
    tw.set_now(late);
    ok(&mut tw, c.ann, "+party/role Bob=rigger");
    let deadline = party(&tw, c.id).expires_at;

    let after = 1_000 + PARTY_IDLE_TTL + 1;
    tw.set_now(after);
    tw.fire_due(after.saturating_mul(1_000));

    let p = party(&tw, c.id);
    assert!(p.is_forming());
    assert!(!p.is_invited(c.cid), "the lapsed invitation was pruned");
    assert_eq!(p.expires_at, deadline, "pruning is not activity");
    hidden(&mut tw, c.cid, "+party/accept 0");
}

/// §3.6: a `Locked` party never expires — its contract's own deadline governs it, and
/// this crate cannot read that deadline.
#[test]
fn a_locked_party_never_expires() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    lock_at(&mut tw, &mut st, c.id, 77);

    let after = 1_000 + PARTY_IDLE_TTL * 3;
    tw.set_now(after);
    tw.fire_due(after.saturating_mul(1_000));

    assert_eq!(
        status(&tw, c.id),
        PartyStatus::Locked {
            by: ContractRef(77)
        }
    );
    assert_eq!(store(&tw).live_count(), 1);
}

// ---------------------------------------------------------------------------
// 5. Locked
// ---------------------------------------------------------------------------

/// §3.6: `Locked` refuses **every** membership change. Asserted verb by verb.
///
/// Since the E6a verify fold (D6) the lock also **prunes** the outstanding
/// invitations, so `/accept` and `/decline` from a former invitee no longer reach the
/// locked refusal at all — they reach `NO_SUCH_PARTY`, which is the stronger answer
/// and the one `vf_d6_…` asserts. Everything a *member* can try still refuses as
/// locked.
#[test]
fn locked_refuses_every_membership_change() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    let dee = tw.spawn_player("Dee");
    let before = party(&tw, c.id);
    lock_at(&mut tw, &mut st, c.id, 77);

    for (actor, line) in [
        (c.ann, "+party/invite Dee"),
        (c.ann, "+party/uninvite Cid"),
        (c.bob, "+party/leave"),
        (c.ann, "+party/kick Bob"),
        (c.ann, "+party/role Bob=face"),
        (c.ann, "+party/disband"),
    ] {
        let t = err(&mut tw, actor, line);
        assert!(
            t.contains("locked to a job"),
            "`{line}` must refuse as locked, got: {t}"
        );
    }
    for line in ["+party/accept 0", "+party/decline 0"] {
        let t = err(&mut tw, c.cid, line);
        assert!(
            t.contains(mush_party::NO_SUCH_PARTY),
            "`{line}` from a pruned invitee must hide the party, got: {t}"
        );
    }

    let after = party(&tw, c.id);
    assert_eq!(after.members, before.members, "the roster did not move");
    assert!(
        after.invited.is_empty(),
        "the lock did not prune the outstanding invitations (D6)"
    );
    assert_eq!(after.roles, before.roles);
    assert!(!after.is_member(dee));
}

/// §3.6: a substitution needs the amendment. `lock` → the change is refused →
/// `unlock` → `Forming` → the change works.
#[test]
fn a_substitution_needs_the_amendment_and_returns_to_forming() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    lock_at(&mut tw, &mut st, c.id, 77);
    err(&mut tw, c.ann, "+party/kick Bob");
    assert_eq!(members(&tw, c.id), vec![c.ann, c.bob]);

    // The ruleset amends its contract, then calls unlock.
    unlock_at(&mut tw, &mut st, c.id);
    assert_eq!(status(&tw, c.id), PartyStatus::Forming);

    ok(&mut tw, c.ann, "+party/kick Bob");
    assert_eq!(members(&tw, c.id), vec![c.ann]);
    ok(&mut tw, c.ann, "+party/invite Zed");
}

/// `unlock` refreshes the idle clock: a party locked for longer than the TTL must not
/// come back to `Forming` already past its deadline.
#[test]
fn unlock_refreshes_the_idle_clock() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    lock_at(&mut tw, &mut st, c.id, 77);

    let much_later = 1_000 + PARTY_IDLE_TTL * 2;
    tw.set_now(much_later);
    unlock_at(&mut tw, &mut st, c.id);
    assert_eq!(party(&tw, c.id).expires_at, much_later + PARTY_IDLE_TTL);

    tw.fire_due(much_later.saturating_mul(1_000));
    assert_eq!(status(&tw, c.id), PartyStatus::Forming);
}

/// §3.6: `lock`/`release`/`unlock` refuse from the wrong state, with the right
/// [`PartyError`], and change nothing when they do.
#[test]
fn the_seams_refuse_from_the_wrong_state() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);

    // No such party.
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::lock(ctx, PartyId(99), ContractRef(1))
    });
    assert_eq!(r, Err(PartyError::NoStanding));
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::release(ctx, PartyId(99), DisbandCause::Settled)
    });
    assert_eq!(r, Err(PartyError::NoStanding));
    let (r, _) = with_ctx(&mut tw, |ctx| mush_party::unlock(ctx, PartyId(99)));
    assert_eq!(r, Err(PartyError::NoStanding));

    // Forming: release and unlock are both wrong-state.
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::release(ctx, PartyId(0), DisbandCause::Settled)
    });
    assert_eq!(r, Err(PartyError::State));
    let (r, _) = with_ctx(&mut tw, |ctx| mush_party::unlock(ctx, PartyId(0)));
    assert_eq!(r, Err(PartyError::State));
    assert_eq!(status(&tw, c.id), PartyStatus::Forming);

    // Locked: a second lock is wrong-state.
    lock_at(&mut tw, &mut st, c.id, 77);
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::lock(ctx, PartyId(0), ContractRef(2))
    });
    assert_eq!(r, Err(PartyError::State));
    assert_eq!(
        status(&tw, c.id),
        PartyStatus::Locked {
            by: ContractRef(77)
        },
        "a refused lock did not re-point the contract"
    );

    // Disbanded: everything is wrong-state, forever.
    release_at(&mut tw, &mut st, c.id, DisbandCause::Settled);
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::lock(ctx, PartyId(0), ContractRef(3))
    });
    assert_eq!(r, Err(PartyError::State));
    let (r, _) = with_ctx(&mut tw, |ctx| mush_party::unlock(ctx, PartyId(0)));
    assert_eq!(r, Err(PartyError::State));
    let (r, _) = with_ctx(&mut tw, |ctx| {
        mush_party::release(ctx, PartyId(0), DisbandCause::Released)
    });
    assert_eq!(r, Err(PartyError::State));
    assert_eq!(
        status(&tw, c.id),
        PartyStatus::Disbanded {
            how: DisbandCause::Settled
        }
    );
}

// ---------------------------------------------------------------------------
// 6. Which party? — the disambiguation rule
// ---------------------------------------------------------------------------

/// With more than one candidate the party-less verbs refuse and list the ids; the
/// explicit `<id>`-first form then works. A lone dbref is never read as a party id.
#[test]
fn ambiguity_refuses_with_the_ids_and_the_explicit_form_works() {
    let mut tw = boot();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");
    ok(&mut tw, ann, "+party/create First");
    ok(&mut tw, ann, "+party/create Second");
    ok(&mut tw, ann, "+party/invite 1 Bob");
    ok(&mut tw, bob, "+party/accept 1");

    let t = err(&mut tw, ann, "+party/disband");
    assert!(t.contains("You lead more than one party"), "{t}");
    assert!(t.contains("0, 1"), "the candidate ids are named: {t}");

    let t = err(&mut tw, ann, "+party/kick Bob");
    assert!(t.contains("+party/kick <id> <who>"), "{t}");

    // A lone dbref is a target, never a party id: Bob is not in party #<bob>.
    let t = err(&mut tw, ann, &format!("+party/kick #{}", bob.0));
    assert!(t.contains("You lead more than one party"), "{t}");

    ok(&mut tw, ann, &format!("+party/kick 1 #{}", bob.0));
    assert_eq!(members(&tw, PartyId(1)), vec![ann]);
    ok(&mut tw, ann, "+party/disband 0");
    assert_eq!(
        status(&tw, PartyId(0)),
        PartyStatus::Disbanded {
            how: DisbandCause::Disbanded
        }
    );
    // One candidate left: the bare form resolves again.
    ok(&mut tw, ann, "+party/disband");
    assert!(party(&tw, PartyId(1)).is_terminal());
    // None left: the refusal hides.
    hidden(&mut tw, ann, "+party/disband");
}

// ---------------------------------------------------------------------------
// 7. Reboot
// ---------------------------------------------------------------------------

/// §3.6: reboot at **every** status — `Forming`, `Locked`, and each `DisbandCause` —
/// round-trips through the wire.
#[test]
fn reboot_round_trips_every_status() {
    let mut tw = boot();
    let mut st = Persisted::default();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");

    // 0: expires on the tick.
    ok(&mut tw, ann, "+party/create Ghosts");
    let after = 1_000 + PARTY_IDLE_TTL + 1;
    tw.set_now(after);
    tw.fire_due(after.saturating_mul(1_000));
    assert_eq!(
        status(&tw, PartyId(0)),
        PartyStatus::Disbanded {
            how: DisbandCause::Expired
        }
    );

    // 1: the leader disbands it.
    ok(&mut tw, ann, "+party/create Quitters");
    ok(&mut tw, ann, "+party/disband 1");
    // 2: the last member leaves it.
    ok(&mut tw, ann, "+party/create Solo");
    ok(&mut tw, ann, "+party/leave 2");
    // 3: locked, then settled.
    ok(&mut tw, ann, "+party/create Paid");
    lock_at(&mut tw, &mut st, PartyId(3), 300);
    release_at(&mut tw, &mut st, PartyId(3), DisbandCause::Settled);
    // 4: locked, then released.
    ok(&mut tw, ann, "+party/create Refunded");
    lock_at(&mut tw, &mut st, PartyId(4), 400);
    release_at(&mut tw, &mut st, PartyId(4), DisbandCause::Released);
    // 5: still forming, with a roster, a role and an invitation.
    ok(&mut tw, ann, "+party/create Live");
    ok(&mut tw, ann, "+party/invite 5 Bob");
    ok(&mut tw, bob, "+party/accept 5");
    ok(&mut tw, ann, "+party/role 5 Bob=decker");
    // 6: locked and staying that way.
    ok(&mut tw, ann, "+party/create Frozen");
    lock_at(&mut tw, &mut st, PartyId(6), 600);

    st.sync(&mut tw);
    let before: Vec<Party> = store(&tw).parties().cloned().collect();
    assert_eq!(before.len(), 7);
    let next_id = store(&tw).meta_doc();

    reboot(&mut tw, st.kv());

    let after: Vec<Party> = store(&tw).parties().cloned().collect();
    assert_eq!(after, before, "every status round-trips byte for byte");
    assert_eq!(
        store(&tw).meta_doc(),
        next_id,
        "the allocator floor survives"
    );
    assert_eq!(store(&tw).live_count(), 2, "Live and Frozen");
    assert_eq!(
        status(&tw, PartyId(6)),
        PartyStatus::Locked {
            by: ContractRef(600)
        }
    );
    assert_eq!(
        party(&tw, PartyId(5)).role_of(bob).map(SmolStr::as_str),
        Some("decker")
    );

    // And the world still works afterwards.
    ok(&mut tw, ann, "+party/kick 5 Bob");
    assert_eq!(members(&tw, PartyId(5)), vec![ann]);
}

/// One way to corrupt a persisted `party:{id}` document.
type Breakage = Box<dyn Fn(&mut serde_json::Value)>;

/// §3.6 / the E5a fold rule: a document that violates an invariant is dropped
/// **loudly** and the world still boots — the other parties load, the allocator floor
/// still comes off the key, and a `Del` fixup keeps the store matching RAM.
#[test]
fn a_document_that_breaks_an_invariant_is_dropped_and_the_boot_survives() {
    let mut tw = boot();
    let mut st = Persisted::default();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");
    ok(&mut tw, ann, "+party/create Keeper");
    ok(&mut tw, ann, "+party/create Doomed");
    ok(&mut tw, ann, "+party/invite 1 Bob");
    ok(&mut tw, bob, "+party/accept 1");
    st.sync(&mut tw);
    let clean = st.kv();

    let breakages: Vec<(&str, Breakage)> = vec![
        (
            "nine members",
            Box::new(|v: &mut serde_json::Value| {
                v["members"] = serde_json::json!([2, 3, 4, 5, 6, 7, 8, 9, 10]);
                v["leader"] = serde_json::json!(2);
                v["roles"] = serde_json::json!({});
            }),
        ),
        (
            "a role for a non-member",
            Box::new(|v: &mut serde_json::Value| {
                v["roles"] = serde_json::json!({ "4242": "face" });
            }),
        ),
        (
            "a duplicate member",
            Box::new(|v: &mut serde_json::Value| {
                let leader = v["leader"].clone();
                v["members"] = serde_json::json!([leader.clone(), leader]);
            }),
        ),
        (
            "an id that disagrees with its key",
            Box::new(|v: &mut serde_json::Value| {
                v["id"] = serde_json::json!(4242);
            }),
        ),
        (
            "an invitation for a member",
            Box::new(|v: &mut serde_json::Value| {
                let leader = v["leader"].clone();
                v["invited"] = serde_json::json!([{
                    "who": leader.clone(),
                    "by": leader,
                    "at": 1_000,
                    "expires_at": 1_000 + PARTY_IDLE_TTL,
                }]);
            }),
        ),
        (
            "an oversized name",
            Box::new(|v: &mut serde_json::Value| {
                v["name"] = serde_json::json!("x".repeat(mush_party::MAX_PARTY_NAME_BYTES + 1));
            }),
        ),
    ];

    for (what, break_it) in breakages {
        let mut kv = clean.clone();
        patch(&mut kv, "party:1", |v| break_it(v));
        reboot(&mut tw, kv);

        assert!(
            store(&tw).party(PartyId(1)).is_none(),
            "{what}: the bad document must not load"
        );
        assert!(
            store(&tw).party(PartyId(0)).is_some(),
            "{what}: the good document still loads"
        );
        assert_eq!(
            store(&tw).meta_doc(),
            serde_json::json!({ "next_party_id": 2 }),
            "{what}: the key still floors the allocator"
        );

        // The fixup is queued, so the store stops disagreeing with RAM.
        let mut fixups = Persisted::default();
        fixups.sync(&mut tw);
        let deleted = tw.take_module_ops();
        drop(deleted);

        // And the world is usable: a fresh party gets a fresh id, never id 1's.
        let created = ok(&mut tw, ann, "+party/create Recovery");
        assert!(created.contains("Party 2 created"), "{what}: {created}");
        ok(&mut tw, ann, "+party/disband 2");
    }
}

/// The `Del` fixup for a dropped document is actually queued (so a re-fold of the
/// namespace no longer carries it).
#[test]
fn a_dropped_document_is_deleted_from_the_store() {
    let mut tw = boot();
    let mut st = Persisted::default();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    ok(&mut tw, ann, "+party/create Doomed");
    st.sync(&mut tw);
    let mut kv = st.kv();
    patch(&mut kv, "party:0", |v| {
        v["members"] = serde_json::json!([]);
    });

    reboot(&mut tw, kv.clone());
    assert!(store(&tw).party(PartyId(0)).is_none());

    let mut folded = Persisted::default();
    folded.apply(
        kv.into_iter()
            .map(|(key, value)| ModuleOp {
                ns: SmolStr::new(NS),
                op: ModuleWrite::JsonSet { key, value },
            })
            .collect(),
    );
    folded.sync(&mut tw);
    assert!(
        !folded.kv().iter().any(|(k, _)| k == "party:0"),
        "the boot queued a Del for the document it refused"
    );
}

// ---------------------------------------------------------------------------
// 8. Destroyed objects
// ---------------------------------------------------------------------------

/// A destroyed member leaves every live, **unlocked** roster — and a `Locked` roster
/// is left exactly as it is, because it is frozen against a contract this crate
/// cannot read (D-E6-5).
#[test]
fn a_destroyed_member_leaves_an_unlocked_roster_only() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/create Other Crew");
    ok(&mut tw, c.ann, "+party/invite 1 Bob");
    lock_at(&mut tw, &mut st, PartyId(1), 77);

    // The observer is the unit under test, so the event is emitted the way core
    // emits it, through the engine — not through whatever policy guards `@destroy`
    // for players.
    let mut out = Outbox::new();
    let mut fx = Effects::new();
    tw.engine_mut()
        .emit_world_event(&WorldEvent::ObjDestroyed { obj: c.bob }, &mut out, &mut fx);

    let unlocked = party(&tw, c.id);
    assert!(
        !unlocked.is_member(c.bob),
        "an unlocked roster drops a destroyed member"
    );
    assert_eq!(unlocked.members, vec![c.ann]);
    assert!(unlocked.is_forming());

    // The lock pruned Bob's invitation to the second party (D6), so what is asserted
    // here is what remains true: the destroyed member is not on the *roster*, and the
    // observer left the locked party's status and members exactly as they were.
    let locked = party(&tw, PartyId(1));
    assert!(
        !locked.is_invited(c.bob),
        "the lock did not prune the outstanding invitation (D6)"
    );
    assert_eq!(
        locked.members,
        vec![c.ann],
        "a locked party's roster is never edited behind the contract"
    );
    assert_eq!(
        locked.status,
        PartyStatus::Locked {
            by: ContractRef(77)
        }
    );
}

// ---- E6a verify fold ----

/// D6: a stale invitee could watch the crew for the life of the run.
///
/// `may_view` admits an invitee, `Locked` refuses `/uninvite`, and the lock left the
/// invitation standing — so somebody the leader had invited and never removed kept
/// reading the roster of a party that had gone on a job, and nobody could take it away
/// from them. The lock prunes the invitations, because a locked party can neither
/// accept one nor withdraw one.
#[test]
fn vf_d6_the_lock_prunes_outstanding_invitations_and_hides_the_party() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    // Cid holds an outstanding invitation and can see the party.
    assert!(party(&tw, c.id).is_invited(c.cid));
    ok(&mut tw, c.cid, &format!("+party {}", c.id));

    lock_at(&mut tw, &mut st, c.id, 77);

    let p = party(&tw, c.id);
    assert!(p.invited.is_empty(), "the lock left an invitation standing");
    assert!(!p.is_invited(c.cid));
    assert_eq!(p.members, vec![c.ann, c.bob], "the roster moved");
    // And the un-accepted invitee is now told exactly what a stranger is told.
    hidden(&mut tw, c.cid, &format!("+party {}", c.id));
    // A member still reads it.
    ok(&mut tw, c.bob, &format!("+party {}", c.id));
}

/// D6: the `ContractRef` a locked party carries is the ruleset's handle, and a member
/// render never names it. It is an economy-side contract id the party cannot itself
/// interpret and whose own view gate never admitted the crew.
#[test]
fn vf_d6_a_members_view_names_no_contract_id() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    lock_at(&mut tw, &mut st, c.id, 4_242);

    let mine = ok(&mut tw, c.bob, &format!("+party {}", c.id));
    assert!(
        mine.contains("locked to a job"),
        "a member is not told the party is on a job: {mine}"
    );
    assert!(
        !mine.contains("4242"),
        "the contract id leaked to a member: {mine}"
    );
    // Staff, who may already read the contract through the economy's own surface,
    // keep the handle for support.
    let theirs = ok(&mut tw, GOD, &format!("+party {}", c.id));
    assert!(theirs.contains("4242"), "staff lost the handle: {theirs}");
}

#[test]
fn disbanded_parties_are_bounded_in_ram_and_persisted_kv() {
    let mut tw = boot();
    let mut st = Persisted::default();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");

    // Keep one live party alongside the churn so we prove live records are never evicted.
    ok(&mut tw, ann, "+party/create Keeper");
    let keeper = PartyId(0);

    let churn = mush_party::MAX_RETAINED_DISBANDED_PARTIES + 20;
    for n in 0..churn {
        ok(&mut tw, ann, &format!("+party/create Temp{n}"));
        let id = PartyId((n + 1) as u64);
        ok(&mut tw, ann, &format!("+party/disband {id}"));
    }
    st.sync(&mut tw);

    let total_terminal = store(&tw).parties().filter(|p| p.is_terminal()).count();
    assert_eq!(
        total_terminal,
        mush_party::MAX_RETAINED_DISBANDED_PARTIES,
        "terminal party retention must stay bounded"
    );
    assert!(
        store(&tw).party(keeper).is_some(),
        "live party must never be evicted"
    );
    // Oldest disbanded party (PartyId(1)) was pruned; newest remains for recent audit visibility.
    assert!(store(&tw).party(PartyId(1)).is_none());
    let newest = PartyId(churn as u64);
    assert!(store(&tw).party(newest).is_some());
    assert!(ok(&mut tw, ann, &format!("+party {newest}")).contains("disbanded"));

    // Persisted KV matches RAM and preserves the allocator floor across reboot.
    let kv = st.kv();
    let persisted_parties = kv.iter().filter(|(k, _)| k.starts_with("party:")).count();
    assert_eq!(
        persisted_parties,
        mush_party::MAX_RETAINED_DISBANDED_PARTIES + 1
    );
    reboot(&mut tw, kv);
    assert_eq!(
        store(&tw).meta_doc(),
        serde_json::json!({ "next_party_id": (churn + 1) as u64 })
    );
    assert_eq!(store(&tw).live_count(), 1);
    assert_eq!(
        store(&tw).parties().filter(|p| p.is_terminal()).count(),
        mush_party::MAX_RETAINED_DISBANDED_PARTIES
    );
}

/// P2-MOD-35: Leader-leave handoff enforces `MAX_PARTIES_PER_LEADER`, skipping
/// members already at cap and disbanding the party when no remaining member can
/// take leadership; active party memberships are also bounded per member.
#[test]
fn p2_mod_35_leader_handoff_enforces_per_leader_cap_and_member_cap() {
    let mut tw = boot();
    tw.set_now(1_000);
    let ann = tw.spawn_player("Ann");
    let bob = tw.spawn_player("Bob");
    let cal = tw.spawn_player("Cal");

    // Bob already leads MAX_PARTIES_PER_LEADER parties.
    for i in 0..MAX_PARTIES_PER_LEADER {
        ok(&mut tw, bob, &format!("+party/create BobCrew{i}"));
    }
    assert_eq!(
        store(&tw).live_parties_led_by(bob).len(),
        MAX_PARTIES_PER_LEADER
    );

    // 1. Ann creates a party with Bob first, then Cal. When Ann leaves, Bob is
    //    at cap so leadership skips Bob and passes to Cal.
    ok(&mut tw, ann, "+party/create SkipBob");
    let p_skip = store(&tw).live_parties_led_by(ann)[0];
    ok(&mut tw, ann, &format!("+party/invite {p_skip} Bob"));
    ok(&mut tw, bob, &format!("+party/accept {p_skip}"));
    ok(&mut tw, ann, &format!("+party/invite {p_skip} Cal"));
    ok(&mut tw, cal, &format!("+party/accept {p_skip}"));

    ok(&mut tw, ann, &format!("+party/leave {p_skip}"));
    let rec_skip = store(&tw).party(p_skip).unwrap();
    assert!(!rec_skip.is_terminal(), "Cal was eligible to lead");
    assert_eq!(
        rec_skip.leader, cal,
        "leadership must skip capped Bob and pass to Cal"
    );
    assert_eq!(
        store(&tw).live_parties_led_by(bob).len(),
        MAX_PARTIES_PER_LEADER
    );

    // 2. Ann creates a party with ONLY capped Bob as member. When Ann leaves,
    //    no surviving member is eligible so the party disbands cleanly.
    ok(&mut tw, ann, "+party/create OnlyBob");
    let p_only = store(&tw).live_parties_led_by(ann)[0];
    ok(&mut tw, ann, &format!("+party/invite {p_only} Bob"));
    ok(&mut tw, bob, &format!("+party/accept {p_only}"));
    let leave_out = ok(&mut tw, ann, &format!("+party/leave {p_only}"));
    assert!(
        leave_out.contains("disbanded"),
        "party with only capped survivors must disband: {leave_out}"
    );
    let rec_only = store(&tw).party(p_only).unwrap();
    assert!(rec_only.is_terminal(), "party must be disbanded");
    assert_eq!(
        store(&tw).live_parties_led_by(bob).len(),
        MAX_PARTIES_PER_LEADER,
        "Bob must never exceed MAX_PARTIES_PER_LEADER via leader leave"
    );

    // 3. Per-member active membership cap prevents unbounded party joining.
    let joiner = tw.spawn_player("Joiner");
    let mut leaders = Vec::new();
    let mut party_ids = Vec::new();
    for idx in 0..=mush_party::MAX_PARTIES_PER_MEMBER {
        let l = tw.spawn_player(&format!("Leader{idx}"));
        ok(&mut tw, l, &format!("+party/create Crew{idx}"));
        let pid = store(&tw).live_parties_led_by(l)[0];
        ok(&mut tw, l, &format!("+party/invite {pid} Joiner"));
        leaders.push(l);
        party_ids.push(pid);
    }
    for &pid in &party_ids[..mush_party::MAX_PARTIES_PER_MEMBER] {
        ok(&mut tw, joiner, &format!("+party/accept {pid}"));
    }
    let over = err(
        &mut tw,
        joiner,
        &format!(
            "+party/accept {}",
            party_ids[mush_party::MAX_PARTIES_PER_MEMBER]
        ),
    );
    assert!(
        over.contains(&format!(
            "already in {} parties",
            mush_party::MAX_PARTIES_PER_MEMBER
        )),
        "expected per-member cap refusal: {over}"
    );
}

// ---------------------------------------------------------------------------
// The `party` feed (doc 53 unit CL.27)
// ---------------------------------------------------------------------------

#[path = "../../tacsim/tests/support/port_sample.rs"]
mod port_sample;

/// The feed as `who`'s client asks for it with `args`, or nothing when the server refuses.
fn ask(tw: &mut TestWorld, who: ObjId, args: Value) -> Option<Value> {
    let (mut out, mut fx) = (Outbox::new(), Effects::new());
    tw.engine_mut().step(
        Inbound::Query {
            conn: 1,
            actor: who,
            id: 1,
            name: mush_party::PARTY_FEED.into(),
            args,
        },
        &mut out,
        &mut fx,
    );
    out.events().iter().find_map(|(_, event)| match event {
        OutputEvent::Reply { event, .. } => match event.as_ref() {
            OutputEvent::Panel { data, .. } => Some(data.clone()),
            _ => None,
        },
        _ => None,
    })
}

/// The whole feed, as `who` reads it.
fn feed(tw: &mut TestWorld, who: ObjId) -> Value {
    ask(tw, who, json!({ "sections": ["parties", "invitations"] })).expect("the feed answers")
}

fn rows<'a>(frame: &'a Value, section: &str) -> &'a [Value] {
    frame[section]["rows"].as_array().expect("a list")
}

/// Every name, id and word in `v`, apart from the refusals and the time an invitation ends.
fn words(v: &Value, found: &mut Vec<String>) {
    match v {
        Value::Object(fields) => {
            for (key, value) in fields {
                if !key.ends_with("_blocked_text") && key != "expires_utc" {
                    words(value, found);
                }
            }
        }
        Value::Array(items) => items.iter().for_each(|item| words(item, found)),
        Value::String(word) => found.push(word.clone()),
        Value::Number(id) => found.push(id.to_string()),
        Value::Null | Value::Bool(_) => {}
    }
}

/// A member, somebody invited and a stranger each read what `+party` tells them, and staff read no
/// more than anybody.
#[test]
fn the_feed_tells_each_reader_what_party_tells_them() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/role Bob=face");
    for (who, in_parties, invited_to) in [
        (c.ann, 1, 0),
        (c.bob, 1, 0),
        (c.cid, 0, 1),
        (c.outsider, 0, 0),
        (GOD, 0, 0),
    ] {
        let told = ok(&mut tw, who, "+party");
        let frame = feed(&mut tw, who);
        let lists = [("parties", in_parties), ("invitations", invited_to)];
        for (section, total) in lists {
            assert_eq!(frame[section]["total"], total, "{section} of {who}");
            let mut found = Vec::new();
            words(&frame[section]["rows"], &mut found);
            for word in found {
                assert!(told.contains(&word), "{who} reads {word:?}, not in: {told}");
            }
        }
    }

    let person = |id: ObjId, name: &str| json!({ "id": id.to_string(), "name": name });
    let ends = 1_000 + PARTY_IDLE_TTL;
    let not_yours = "You do not lead that party.";
    let member = |id: ObjId, name: &str, role: Value| {
        json!({
            "id": id.to_string(),
            "name": name,
            "role": role,
            "can_kick": false,
            "kick_blocked_text": not_yours,
        })
    };
    assert_eq!(
        feed(&mut tw, c.bob)["parties"]["rows"],
        json!([{
            "id": 0,
            "name": "Wrecking Crew",
            "state": "forming",
            "leader": person(c.ann, "Ann"),
            "members": [member(c.ann, "Ann", Value::Null), member(c.bob, "Bob", json!("face"))],
            "invited": [{ "id": c.cid.to_string(), "name": "Cid", "expires_utc": ends }],
            "can_invite": false,
            "invite_blocked_text": not_yours,
            "can_uninvite": false,
            "uninvite_blocked_text": not_yours,
            "can_set_role": false,
            "set_role_blocked_text": not_yours,
            "can_disband": false,
            "disband_blocked_text": not_yours,
            "can_leave": true,
            "leave_blocked_text": null,
        }])
    );
    // Not the roster, which the invitation does not tell.
    assert_eq!(
        feed(&mut tw, c.cid)["invitations"]["rows"],
        json!([{
            "party": { "id": 0, "name": "Wrecking Crew" },
            "from": person(c.ann, "Ann"),
            "expires_utc": ends,
            "can_accept": true,
            "accept_blocked_text": null,
            "can_decline": true,
            "decline_blocked_text": null,
        }])
    );
    // A stranger reads what a world with no party in it shows.
    let mut empty = boot();
    empty.set_now(1_000);
    let nobody = empty.spawn_player("Zed");
    let (stranger, nothing) = (feed(&mut tw, c.outsider), feed(&mut empty, nobody));
    assert_eq!(stranger, nothing);
}

/// The contract behind a locked party is the ruleset's, and no row names it, not even to staff who
/// are in the party.
#[test]
fn the_feed_names_no_contract() {
    let mut tw = boot();
    let mut st = Persisted::default();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, &format!("+party/invite {GOD}"));
    ok(&mut tw, GOD, "+party/accept 0");
    lock_at(&mut tw, &mut st, c.id, 4_242);
    for who in [c.bob, GOD] {
        let frame = feed(&mut tw, who);
        assert_eq!(rows(&frame, "parties")[0]["state"], "locked");
        assert!(!frame.to_string().contains("4242"), "{frame}");
    }
    // The lock dropped Cid's invitation.
    assert_eq!(feed(&mut tw, c.cid)["invitations"]["total"], 0);
}

/// Builds one case of [`every_gate_answers_as_its_command_does`] and says who reads it.
type Case = fn(&mut TestWorld) -> ObjId;

/// Everybody of `n` in a party of `leader`'s, after its leader.
fn fill(tw: &mut TestWorld, leader: ObjId, id: u64, crowd: &[ObjId]) {
    for who in crowd {
        ok(tw, leader, &format!("+party/invite {id} {who}"));
        ok(tw, *who, &format!("+party/accept {id}"));
    }
}

/// Who reads, a refusal that one of their gates must hold (none where each is open), and the world.
const CASES: [(&str, &str, Case); 12] = [
    ("the leader", "use +party/disband", |tw| crew(tw, 1_000).ann),
    ("a member", "You do not lead", |tw| crew(tw, 1_000).bob),
    ("somebody invited", "", |tw| crew(tw, 1_000).cid),
    ("a stranger", "", |tw| crew(tw, 1_000).outsider),
    ("the leader of a locked party", "locked to a job", |tw| {
        let c = crew(tw, 1_000);
        lock_at(tw, &mut Persisted::default(), c.id, 77);
        c.ann
    }),
    ("a member of a locked party", "locked to a job", |tw| {
        let c = crew(tw, 1_000);
        lock_at(tw, &mut Persisted::default(), c.id, 77);
        c.bob
    }),
    (
        "a leader with no invitation left",
        "already has 16 invitations",
        |tw| {
            let c = crew(tw, 1_000);
            for who in crowd(tw, "Guest", MAX_PARTY_INVITES - 1) {
                ok(tw, c.ann, &format!("+party/invite {who}"));
            }
            c.ann
        },
    ),
    ("an invitation to a full party", "is full", |tw| {
        let c = crew(tw, 1_000);
        let others = crowd(tw, "Guest", MAX_PARTY_SIZE - 2);
        fill(tw, c.ann, 0, &others);
        c.cid
    }),
    ("an invitation that has lapsed", "has expired", |tw| {
        let c = crew(tw, 1_000);
        tw.set_now(1_000 + PARTY_IDLE_TTL);
        c.cid
    }),
    ("somebody who leads all they may", "already lead 4", |tw| {
        let ann = tw.spawn_player("Ann");
        for n in 0..MAX_PARTIES_PER_LEADER {
            ok(tw, ann, &format!("+party/create Crew {n}"));
        }
        ann
    }),
    (
        "somebody who is in all they may, with one more invitation",
        "already in 16 parties",
        |tw| {
            let bob = tw.spawn_player("Bob");
            for id in 0..=mush_party::MAX_PARTIES_PER_MEMBER {
                let leader = tw.spawn_player(&format!("Leader{id}"));
                ok(tw, leader, &format!("+party/create Crew {id}"));
                ok(tw, leader, "+party/invite Bob");
                if id < mush_party::MAX_PARTIES_PER_MEMBER {
                    ok(tw, bob, &format!("+party/accept {id}"));
                }
            }
            bob
        },
    ),
    // A lock drops the invitations today. A record of before that rule can still hold one.
    ("an invitation in a locked party", "locked to a job", |tw| {
        let c = crew(tw, 1_000);
        let mut st = Persisted::default();
        st.sync(tw);
        let mut kv = st.kv();
        patch(&mut kv, "party:0", |doc| {
            doc["status"] = json!({ "Locked": { "by": 77 } });
        });
        reboot(tw, kv);
        c.cid
    }),
];

/// One gate of a frame: its key, its answer, its reason, and a command that it speaks for.
fn gate(row: &Value, verb: &str, command: String) -> (String, bool, Value, String) {
    let key = format!("can_{verb}");
    let can = row[key.as_str()].as_bool().expect("a gate");
    let text = row[format!("{verb}_blocked_text")].clone();
    (key, can, text, command)
}

fn gates(frame: &Value, spare: ObjId) -> Vec<(String, bool, Value, String)> {
    let id = |v: &Value| v["id"].as_str().expect("a person").to_owned();
    let mut all = vec![gate(frame, "create", "+party/create Another".into())];
    for p in rows(frame, "parties") {
        let n = &p["id"];
        let members = p["members"].as_array().expect("members");
        let invited = p["invited"].as_array().expect("invited");
        for m in members {
            all.push(gate(m, "kick", format!("+party/kick {n} {}", id(m))));
        }
        let first = id(&members[0]);
        let guest = invited.first().map_or(spare.to_string(), id);
        all.push(gate(p, "invite", format!("+party/invite {n} {spare}")));
        all.push(gate(p, "set_role", format!("+party/role {n} {first}=face")));
        all.push(gate(p, "disband", format!("+party/disband {n}")));
        all.push(gate(p, "leave", format!("+party/leave {n}")));
        let uninvite = gate(p, "uninvite", format!("+party/uninvite {n} {guest}"));
        // With nobody invited there is nobody to try it on.
        if !invited.is_empty() || !uninvite.1 {
            all.push(uninvite);
        }
    }
    for i in rows(frame, "invitations") {
        let n = &i["party"]["id"];
        all.push(gate(i, "accept", format!("+party/accept {n}")));
        all.push(gate(i, "decline", format!("+party/decline {n}")));
    }
    all
}

/// Every `can_` is what its command does in the same world, and the text beside a false one is the
/// line that the command refuses with. Each gate of the clients' sample is seen both open and shut.
#[test]
fn every_gate_answers_as_its_command_does() {
    let world = |case: Case| {
        let mut tw = boot();
        let spare = tw.spawn_player("Spare");
        let reader = case(&mut tw);
        (tw, spare, reader)
    };
    let mut seen = BTreeSet::new();
    for (name, refusal, case) in CASES {
        let (mut tw, spare, reader) = world(case);
        let reasons: Vec<String> = gates(&feed(&mut tw, reader), spare)
            .iter()
            .filter_map(|(_, _, text, _)| text.as_str().map(str::to_owned))
            .collect();
        let held = reasons.iter().any(|text| text.contains(refusal));
        assert_eq!(held, !refusal.is_empty(), "{name}: {reasons:?}");
        for (key, can, text, command) in gates(&feed(&mut tw, reader), spare) {
            let (mut tw, _, reader) = world(case);
            let events = tw.run(reader, &command);
            let answer = texts(&events);
            assert_eq!(
                has_error(&events),
                !can,
                "{name}: {key}, {command}: {answer}"
            );
            if can {
                assert_eq!(text, Value::Null, "{name}: {key}");
            } else {
                let text = text.as_str().expect("a reason");
                assert!(
                    answer.contains(text),
                    "{name}: {key} says {text:?}: {answer}"
                );
            }
            seen.insert((key, can));
        }
    }
    let mut in_sample = BTreeSet::new();
    gate_keys(&sample_frame(), &mut in_sample);
    let both = in_sample
        .iter()
        .flat_map(|key| [(key.clone(), false), (key.clone(), true)]);
    assert_eq!(seen, both.collect());
}

fn gate_keys(v: &Value, keys: &mut BTreeSet<String>) {
    match v {
        Value::Object(fields) => {
            for (key, value) in fields {
                if key.starts_with("can_") || key.starts_with("may_") {
                    keys.insert(key.clone());
                }
                gate_keys(value, keys);
            }
        }
        Value::Array(items) => items.iter().for_each(|item| gate_keys(item, keys)),
        _ => {}
    }
}

/// `party.json`, the clients' sample: somebody who leads one party, is in a locked one, and holds
/// two invitations, the second to a party that is full.
fn sample_frame() -> Value {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    ok(&mut tw, c.ann, "+party/role Bob=face");
    let [dee, eve, fay] = ["Dee", "Eve", "Fay"].map(|name| tw.spawn_player(name));
    ok(&mut tw, dee, "+party/create Night Shift");
    fill(&mut tw, dee, 1, &[c.ann]);
    lock_at(&mut tw, &mut Persisted::default(), PartyId(1), 77);
    ok(&mut tw, eve, "+party/create Long Haul");
    ok(&mut tw, eve, "+party/invite Ann");
    ok(&mut tw, fay, "+party/create Full House");
    ok(&mut tw, fay, "+party/invite Ann");
    let others = crowd(&mut tw, "Guest", MAX_PARTY_SIZE - 1);
    fill(&mut tw, fay, 3, &others);
    feed(&mut tw, c.ann)
}

#[test]
fn the_clients_sample_matches_the_live_frame() {
    let shown = [
        "/parties/rows/0/members/1/role",
        "/parties/rows/0/members/0/kick_blocked_text",
        "/parties/rows/0/invited/0/expires_utc",
        "/parties/rows/1/leave_blocked_text",
        "/invitations/rows/0/expires_utc",
        "/invitations/rows/1/accept_blocked_text",
    ];
    port_sample::hold_sample("party.json", &sample_frame(), &shown).expect("the sample");
}

/// Nobody joins on a lapsed invitation, and the attempt uses it up.
#[test]
fn a_lapsed_invitation_goes_when_it_is_tried() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    tw.set_now(1_000 + PARTY_IDLE_TTL);
    let _ = tw.take_module_ops();
    let answer = err(&mut tw, c.cid, "+party/accept 0");
    assert!(answer.contains("That invitation has expired."), "{answer}");
    assert_eq!(members(&tw, c.id), [c.ann, c.bob]);
    // It is written too, though the command was refused.
    let written = tw.take_module_ops().into_iter().find_map(|op| match op.op {
        ModuleWrite::JsonSet { value, .. } => Some(value),
        _ => None,
    });
    assert_eq!(written.expect("the party")["invited"], json!([]));
    hidden(&mut tw, c.cid, "+party/accept 0");
}

/// `panel.changed` counts a section for whoever has a new answer in it, and for nobody else. An
/// invited person does not learn that somebody else was invited, joined or got a role.
#[test]
fn a_write_is_told_to_whoever_reads_it() {
    let mut tw = boot();
    tw.set_now(1_000);
    let names = ["Ann", "Bob", "Cid", "Dan", "Zed"];
    let people = names.map(|name| tw.spawn_player(name));
    let [ann, bob, _, _, zed] = people;
    let id = PartyId(0);
    let later = 1_000 + PARTY_IDLE_TTL;

    type Act<'a> = &'a dyn Fn(&mut TestWorld);
    let say = |who: ObjId, line: &'static str| {
        move |tw: &mut TestWorld| {
            tw.run(who, line);
        }
    };
    let tick = |at: i64| {
        move |tw: &mut TestWorld| {
            tw.set_now(at);
            tw.fire_due(at.saturating_mul(1_000));
        }
    };
    let lock = |tw: &mut TestWorld| lock_at(tw, &mut Persisted::default(), id, 77);
    let unlock = |tw: &mut TestWorld| unlock_at(tw, &mut Persisted::default(), id);
    let release =
        |tw: &mut TestWorld| release_at(tw, &mut Persisted::default(), id, DisbandCause::Settled);
    // What happens, who is told of `parties`, and who of `invitations`.
    let story: [(&str, Act<'_>, &str, &str); 19] = [
        (
            "Ann starts a party",
            &say(ann, "+party/create Crew"),
            "Ann",
            "Ann",
        ),
        (
            "she invites Bob",
            &say(ann, "+party/invite Bob"),
            "Ann",
            "Bob",
        ),
        ("and Cid", &say(ann, "+party/invite Cid"), "Ann", "Cid"),
        ("Bob joins", &say(bob, "+party/accept 0"), "Ann Bob", "Bob"),
        (
            "he gets a role",
            &say(ann, "+party/role Bob=face"),
            "Ann Bob",
            "",
        ),
        ("Bob may not kick her", &say(bob, "+party/kick Ann"), "", ""),
        ("Bob is in already", &say(ann, "+party/invite Bob"), "", ""),
        ("Zed tries the door", &say(zed, "+party/accept 0"), "", ""),
        // Bob leads now, so Cid's invitation is from him.
        (
            "Ann leaves",
            &say(ann, "+party/leave"),
            "Ann Bob",
            "Ann Cid",
        ),
        (
            "Bob takes Cid's back",
            &say(bob, "+party/uninvite Cid"),
            "Bob",
            "Cid",
        ),
        (
            "he invites Dan",
            &say(bob, "+party/invite Dan"),
            "Bob",
            "Dan",
        ),
        ("the party gets a job", &lock, "Bob", "Dan"),
        ("its terms change", &unlock, "Bob", ""),
        (
            "he invites Cid again",
            &say(bob, "+party/invite Cid"),
            "Bob",
            "Cid",
        ),
        ("nothing is due", &tick(later - 1), "", ""),
        (
            "he is still at it",
            &say(bob, "+party/role Bob=lead"),
            "Bob",
            "",
        ),
        ("Cid's invitation lapses", &tick(later + 60), "Bob", "Cid"),
        ("the party gets a job again", &lock, "Bob", ""),
        ("the job is done", &release, "Bob", "Bob"),
    ];
    let all = |tw: &mut TestWorld| people.map(|who| feed(tw, who));
    for (what, act, parties, invitations) in story {
        let before = all(&mut tw);
        act(&mut tw);
        let after = all(&mut tw);
        for (section, told) in [("parties", parties), ("invitations", invitations)] {
            let key = format!("party/{section}");
            for ((name, old), new) in names.iter().zip(&before).zip(&after) {
                let counted = old["revisions"][key.as_str()] != new["revisions"][key.as_str()];
                let expected = told.split_whitespace().any(|who| who == *name);
                assert_eq!(counted, expected, "{what}: {section} of {name}");
                // Nobody keeps an old answer without a word.
                assert!(counted || old[section] == new[section], "{what}: {name}");
            }
        }
    }
}

/// The last seat of a party changes what somebody invited can do, and so does their own number of
/// parties. Both reach them.
#[test]
fn somebody_invited_is_told_when_they_can_no_longer_accept() {
    let mut tw = boot();
    let c = crew(&mut tw, 1_000);
    let others = crowd(&mut tw, "Guest", MAX_PARTY_SIZE - 2);
    let (last, rest) = others.split_last().expect("a guest");
    fill(&mut tw, c.ann, 0, rest);
    let count = |tw: &mut TestWorld| feed(tw, c.cid)["revisions"]["party/invitations"].clone();
    // Only their own invitation so far, whoever else joined.
    assert_eq!(count(&mut tw), 1);
    fill(&mut tw, c.ann, 0, &[*last]);
    assert_eq!(count(&mut tw), 2);
    ok(&mut tw, c.cid, "+party/create Mine");
    assert_eq!(count(&mut tw), 3);
}

/// What a client may ask for. The rules for a request are `mush_core::panel_wire`'s, and have their
/// test there.
#[test]
fn a_client_asks_for_sections_by_name() {
    let mut tw = boot();
    let ann = tw.spawn_player("Ann");
    let mut keys = |args: Value| -> Option<BTreeSet<String>> {
        let frame = ask(&mut tw, ann, args)?;
        Some(frame.as_object()?.keys().cloned().collect())
    };
    let header = keys(json!({})).expect("the header");
    assert_eq!(
        header.iter().map(String::as_str).collect::<Vec<_>>(),
        [
            "can_create",
            "create_blocked_text",
            "enabled",
            "ic_rate",
            "now_ic",
            "now_utc",
            "params",
            "revisions",
            "schema",
        ]
    );
    for section in ["parties", "invitations"] {
        let mut one = header.clone();
        one.insert(section.to_owned());
        assert_eq!(keys(json!({ "sections": [section] })), Some(one));
    }
    assert_eq!(keys(json!({ "sections": ["members"] })), None);
    assert_eq!(keys(json!({ "party_id": 0 })), None);

    let frame = ask(&mut tw, ann, json!({ "sections": ["invitations"] })).expect("a frame");
    assert_eq!(frame["params"], json!({ "sections": ["invitations"] }));
    assert_eq!(frame["revisions"], json!({ "party/invitations": 0 }));
}

/// Sixteen full parties of people with the longest names do not fit a frame. The parties at the
/// end go and the total stays. Of the invitations there is one more than a list holds.
#[test]
fn a_frame_that_is_too_large_loses_the_end_of_its_longest_list() {
    let mut tw = boot();
    let ann = tw.spawn_player("Ann");
    let long = "\u{10348}".repeat(mush_core::world::MAX_OBJECT_NAME_CHARS - 2);
    let mut npcs = Vec::new();
    for n in 0..MAX_PARTY_SIZE + MAX_PARTY_INVITES {
        let name = format!("{long}{n:02}");
        let npc = tw.world_mut().create(ObjKind::Npc, &name, GOD, None);
        npcs.push(npc.expect("an NPC"));
    }
    let (crew, guests) = npcs.split_at(MAX_PARTY_SIZE);
    let party = |id: u64, members: &[ObjId], invited: &[ObjId]| {
        // A quotation mark takes two bytes in a frame.
        let name = "\"".repeat(mush_party::MAX_PARTY_NAME_BYTES);
        let role = SmolStr::new("\"".repeat(mush_party::MAX_PARTY_ROLE_BYTES));
        let mut p = Party::new(PartyId(id), &name, members[0], 1_000).expect("a party");
        p.members = members.to_vec();
        p.roles = members.iter().map(|who| (*who, role.clone())).collect();
        let invite = |who: &ObjId| Invitation::new(*who, members[0], 1_000);
        p.invited = invited.iter().map(invite).collect();
        let doc = serde_json::to_value(&p).expect("serializes");
        (mush_party::party_key(p.id), doc)
    };
    let joined = mush_party::MAX_PARTIES_PER_MEMBER as u64;
    let mut kv = Vec::new();
    for id in 0..joined {
        let mut members = crew.to_vec();
        *members.last_mut().expect("a member") = ann;
        kv.push(party(id, &members, guests));
    }
    let inviting = LIST_CAP as u64 + 1;
    kv.extend((joined..joined + inviting).map(|id| party(id, crew, &[ann])));
    reboot(&mut tw, kv);

    let frame = feed(&mut tw, ann);
    let bytes = serde_json::to_vec(&frame).expect("bytes").len();
    assert!(bytes <= 128 * 1024, "{bytes}");
    let kept = rows(&frame, "parties").len() as u64;
    assert!(
        kept < joined && kept > joined / 2,
        "{kept} parties in {bytes}"
    );
    assert_eq!(frame["parties"]["truncated"], true);
    assert_eq!(frame["parties"]["total"], joined);
    assert_eq!(rows(&frame, "invitations").len(), LIST_CAP);
    assert_eq!(frame["invitations"]["total"], inviting);
    assert_eq!(frame["invitations"]["truncated"], true);
}

/// CL.10a: an invitation stands in `panel.offers` for the one who holds it, with the clock that ends
/// it, and points at its row. The write tells it by itself, and so does the answer.
#[test]
fn an_invitation_is_an_offer_to_whoever_holds_it() {
    let mut tw = boot();
    tw.set_now(1_000);
    let [ann, bob] = ["Ann", "Bob"].map(|name| tw.spawn_player(name));
    let second = |tw: &mut TestWorld| -> Vec<(Audience, Value)> {
        let now = tw.world().now() + 1;
        tw.set_now(now);
        let mut out = mush_core::Outbox::new();
        tw.engine_mut().send_panel_offers(&mut out);
        let frames = out
            .take()
            .into_iter()
            .filter_map(|(to, event)| match event {
                OutputEvent::Panel { feed, data, .. } if feed == "panel.offers" => {
                    Some((to, data["offers"]["rows"].clone()))
                }
                _ => None,
            });
        frames.collect()
    };
    let _ = second(&mut tw);
    tw.run(ann, "+party/create Crew");
    assert!(second(&mut tw).is_empty(), "nobody is offered anything");
    tw.run(ann, "+party/invite Bob");
    let told = second(&mut tw);
    let [(to, offers)] = told.as_slice() else {
        panic!("Bob alone is told: {told:?}");
    };
    assert_eq!(*to, Audience::Actor(bob));
    let row = rows(&feed(&mut tw, bob), "invitations")[0].clone();
    assert_eq!(offers.as_array().map(Vec::len), Some(1));
    let offer = &offers[0];
    assert_eq!(offer["verb"], "join_party");
    assert_eq!(offer["row"]["match"]["party.id"], row["party"]["id"]);
    let ends = json!({ "clock": "utc", "at": row["expires_utc"] });
    assert_eq!(offer["ends"], ends);
    let line = offer["command"].as_str().expect("a command").to_owned();
    let events = tw.run(bob, &line);
    assert!(!has_error(&events), "{line}: {}", texts(&events));
    assert_eq!(second(&mut tw), [(Audience::Actor(bob), json!([]))]);
}
