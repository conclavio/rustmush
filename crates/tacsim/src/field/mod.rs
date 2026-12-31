//! **The IC field host** (doc 32 cut CF.2, the spine; Q-CF-13 to Q-CF-23, Q-CF-30 to Q-CF-36).
//!
//! A **site** is a piece of ground and its persistent record (`tacsim.field`,
//! [`crate::surface::site_record`]); a **field** is the site while it is promoted — the wall-time
//! host every party on the ground is admitted to; an **engagement** is a Hostile pair fighting in
//! it, and a field may hold none (doc 32 Q-CF-2). This module is the host: it runs one arena
//! kernel task per promoted site through the same seam the OOC range uses (`crate::arena_task`,
//! [`crate::arena_bridge`]), and never touches the match wrapper — no lobby, no centre slot, no
//! entry zone, no elimination, no stock unit, no practice reset, no `SIM` verb (Q-CF-1). What it
//! does borrow is kernel-shaped: the custody check-out (`mush_tactics::custody`), the unit
//! decode (`crate::match_::arena_def`'s readers) and the ROM seal (`crate::match_::seal`).
//!
//! # The lifecycle
//!
//! 1. **Promotion** (Q-CF-14) by either door: a detachment leader's Hostile mark on a party seen
//!    on the presence picture (`+field/mark`, `commands`), or a fire order at a presence row
//!    (`+field/fire`). Either submits `tacsim_field open` ([`provider`]): the site record's flag,
//!    the door that opened it, and every settleable surface act settled in the same bundle
//!    (Q-CF-30, Q-CF-31). **CF.6's hook**: a delivered `ENGAGE` received on the surface is the
//!    leader's mark ([`commands::mark_from_order`]).
//! 2. **Admission** (Q-CF-16, Q-CF-21) on the next `tacsim.field` tick: once no ramp handoff is
//!    in flight on the site, every unit on its ground is placed where the promotion settled it,
//!    checked out under a field custody mark (`mush_sim::deployed::DeployedMark::field`) and
//!    handed to a fresh task with an IC [`crate::arena::FieldHost`] — the opening mark, the
//!    standing friendships, [`crate::arena::party::EndCondition::Host`] — at its surface pose.
//!    Parties take their letters in admission order (`parties`); a bystander nobody marked
//!    reads Unknown and is shootable (Q-CF-9, Q-CF-10). No partial admission ever: a unit that
//!    will not check out refuses the whole field, which demotes at once.
//! 3. **The fight.** Pilots keep their seats; their cockpit verbs reach the task as in the
//!    simulator. Leaders mark and clear marks in the field (`+field/mark <letter>`), which reach
//!    the kernel as `ArenaMsg::Mark`. A fire order's shot resolves in the field's first pulses
//!    under the normal lock rules: the host locks the shooter's own contact on the target once its
//!    sensors hold one, and fires its first weapon; no contact within the window, no shot.
//!    Launches onto the site are refused with the reason (Q-CF-17). **Recovery as exit**
//!    (Q-CF-18, cut CF.5, `exit`): `+tv/<n> recover` or `+sortie/recover` on a unit in the
//!    field asks the kernel to let it go (`ArenaMsg::Withdraw`); beside its carrier's ramp and
//!    under its own power it leaves at the next pulse, is checked in through the IC plan, is
//!    named on the record's promotion, and its recover into the bay runs. The field carries on.
//!    **Crew** (Q-CF-38, Q-CF-39, cut CF.5, [`crew`]): every check-in derives its pilot's
//!    location and condition; a control-section kill incapacitates at once; a stranded character asks for
//!    extraction (`+sortie/extract`) and is at a safe port after `[tacsim.field].extract_s`.
//! 4. **Demotion** (Q-CF-20): the task stops itself with `Disengaged` once no hostile pair has
//!    fired, held another in weapons range or had a round in flight for `[tacsim.field]
//!    .disengage_s` ([`crate::arena_task::FieldTerms`]). `close` checks every unit in through
//!    the IC condition plan (Q-CF-36: only the custody vocabulary, no blanket wreck stamp),
//!    places it at its field pose (Q-CF-31), and submits `tacsim_field close` with every
//!    casualty and wreck at the pose it fell (Q-CF-24).
//! 5. **The IC void rule** (Q-CF-35): a void never restores the check-out snapshot. It demotes
//!    from the last snapshot the world holds; with none, every unit checks in as it went out.
//! 6. **Resume** (Q-CF-33, Q-CF-34): a restart finds the field's live record and snapshot; while
//!    the W-clock is frozen the resume is held, and it runs when the world's clock resumes
//!    (`boot`, a `WorldClockResumed` observer) — never during the countdown.
//!
//! **The clock handoff** (Q-CF-31, Q-CF-32): a drive in flight at promotion stops at the point
//! its leg reached on the campaign clock and the field takes the rig from there on wall time; at
//! demotion the surface takes the field's exact pose and any intent is dropped.

pub mod absent;
pub(crate) mod admit;
pub(crate) mod boarding;
pub(crate) mod boot;
pub mod carrier;
pub(crate) mod close;
pub(crate) mod commands;
pub mod crew;
pub mod eject;
pub(crate) mod exit;
pub(crate) mod ground;
pub(crate) mod home;
pub(crate) mod known;
pub mod notice;
pub(crate) mod orders;
pub(crate) mod parties;
pub(crate) mod posture;
pub mod provider;
pub mod raiders;
pub mod record;
pub(crate) mod segment;
pub mod standing;
pub(crate) mod testimony;

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;
use std::time::Duration;

use mush_core::module::{ModError, Registrar};
use mush_core::{ArgShape, CanonicalId, CommandSpec, Ctx, ObjId, TickCadence, World};

use crate::arena::PartyId;
use crate::arena::party::Mark;
use crate::arena_task::MatchId;
pub use commands::mark_from_order;
pub use crew::{
    CrewCondition, CrewLocation, CrewRecord, NpcExit, crew_location, crew_of, npc_exit_of,
};
/// CF.5's exit acknowledgement, read by a pilot client (doc 32 G-4).
pub use exit::EXIT_ASKED;
pub use parties::friends_on_ground;
pub use provider::{FIELD_ACTION, FIELD_OUTCOME};
pub use record::{FieldLive, FieldParty, FieldUnit, FireRow, OwedExit, PartyKey, PendingFire};

/// The field host's tick: admission, the fire door's lock, and the held resumes' retry.
pub const FIELD_TICK: &str = "tacsim.field";
/// Its period.
pub const FIELD_TICK_PERIOD: Duration = Duration::from_secs(1);
/// The verb.
pub const FIELD_VERB: &str = "+field";
/// **A field opens**, told to everyone on the site (`{n}` the ordinal, `{site}` its name). A
/// player client reads it (the bot's captain, doc 32 G-4), so it is a constant.
pub const FIELD_OPENED: &str =
    "Field {n} is open on {site}: the ground there is tactical until it settles.";
/// **A field demotes**, told to everyone on the site.
pub const FIELD_SETTLED: &str =
    "Field {n} on {site} has settled: the ground there is the surface's again.";
/// `+field`'s line for each field the actor has a party in (`{parties}` the count).
pub const FIELD_STATUS: &str =
    "Field {n} is open on {site}. Your party is {party}; {parties} parties are on the ground.";
/// `+field` with no field holding a party of the actor's.
pub const NO_FIELD: &str = "No field holds a party of yours.";
/// A mark made inside a field (`{party}` the letter, `{word}` `Hostile`, `Friendly` or
/// `unmarked`).
pub const PARTY_MARKED: &str = "Your party now marks party {party} {word}.";
/// A clear of a standing Hostile mark (doc 40 cut FR.1, §4.2: a declared stance or a raider's),
/// which returns to it rather than erasing it.
pub const PARTY_CLEARED_TO_STANDING: &str =
    "Your party's mark on party {party} is cleared to the standing Hostile.";
/// **How long a fire order waits for its shooter's sensors**, arena milliseconds (doc 32
/// Q-CF-14): past it the shot never left the barrel.
pub const FIRE_WINDOW_MS: i64 = 10_000;

/// **A field the host runs**: its task and its live record.
#[derive(Clone, Debug)]
pub(crate) struct Hosted {
    /// The arena task's key in the shared table (RAM only, never a match's number: it is taken
    /// from the top of the key space down, [`FieldBook::next_task`]).
    pub task: MatchId,
    /// The live record.
    pub live: FieldLive,
}

/// **The host's RAM book** (module state). Everything durable is on the site record, the live
/// record (its pending fire order among it, doc 32 §15) and the closing tombstone; this is
/// rebuilt by the boot.
#[derive(Clone, Debug, Default)]
pub struct FieldBook {
    live: BTreeMap<CanonicalId, Hosted>,
    /// Boot resumes held while the W-clock is frozen (Q-CF-33).
    held: BTreeMap<CanonicalId, boot::Held>,
    /// Field-marked units the boot found, by site, for the resume or the void.
    boot_marks: BTreeMap<CanonicalId, BTreeSet<ObjId>>,
    /// Sites whose `close` the host has submitted and not yet seen land.
    closing: BTreeSet<CanonicalId>,
    /// Fire orders waiting for the shooter's sensors, by site.
    fire: BTreeMap<CanonicalId, PendingFire>,
    /// **The rounds each pair of parties exchanged**, by site, then (shooter, victim) (doc 36
    /// cut GC.10's tally, `standing::note_chunk`): counted a chunk, laid on the live record at
    /// each snapshot (doc 40 cut FR.2, [`FieldLive::tally`]) and seeded from it by a resume.
    pub(crate) tally: BTreeMap<CanonicalId, BTreeMap<(PartyId, PartyId), u32>>,
    /// **The marks each party's book holds on another**, by site, then (by, of): a copy of what the
    /// host has sent the field's task, which keeps the books and tells nobody. Laid at admission,
    /// kept with each mark sent, and read back from the snapshot at a resume.
    pub(crate) marks: BTreeMap<CanonicalId, BTreeMap<(PartyId, PartyId), Mark>>,
    /// The last snapshot document each running field's world holds (the void rule's source).
    snapshots: BTreeMap<CanonicalId, serde_json::Value>,
    /// What the boot read: each site's live record and snapshot, for [`boot::phase`].
    boot_docs: BTreeMap<CanonicalId, boot::BootDocs>,
    /// Task keys handed out, counting down from the top of the key space.
    issued: u64,
    /// **Carriers settled on a running field's site and not in it** (doc 36 cut GC.1; Q-36-4),
    /// by site: each owed its admission at its pad, which the kernel's join (GC.1b) makes.
    pub(crate) arrivals: BTreeMap<CanonicalId, BTreeSet<ObjId>>,
    /// **Launches whose join is with the kernel** (doc 40 cut FR.3; §4.4 step 3), by site: the
    /// join's answer is a launch's, not an arrival's ([`carrier::on_joined`]).
    pub(crate) launching: BTreeMap<CanonicalId, BTreeSet<ObjId>>,
    /// **Launches the kernel refused, back aboard** (doc 40 cut FR.3; Q-40-20, §4.4 step 4), by
    /// site: each put down at its ramp and offered again at the next tick, until taken or the
    /// field demotes, and counted by the one count meanwhile.
    pub(crate) relaunch: BTreeMap<CanonicalId, BTreeSet<ObjId>>,
    /// **Hulls out at a ramp going back into the field, their carrier lost** (doc 40, the ramp
    /// exit's boarding window; [`boarding`]), by site: the join's answer seats the pilot again.
    pub(crate) rejoining: BTreeMap<CanonicalId, BTreeSet<ObjId>>,
    /// **The snapshot each site's raider lift check last ran at** (doc 36 cut GC.0), in arena
    /// milliseconds: the check decodes the whole snapshot, so it is paced
    /// ([`raiders::LIFT_CHECK_MS`]).
    pub(crate) lift_checked: BTreeMap<CanonicalId, i64>,
    /// **Who has what in each running field** (doc 45 cut AP.1; [`notice`]), by site: read at
    /// each snapshot, reported and forgotten at the close.
    pub(crate) stakes: BTreeMap<CanonicalId, notice::Stakes>,
    /// Cached decoded snapshot for raider lift/morale checks, keyed by site (M36.1).
    pub(crate) raider_decoded: BTreeMap<CanonicalId, raiders::CachedDecode>,
    /// Bounded pairwise fire ledger `(site, ordinal) -> {(min_actor, max_actor)}` recorded at
    /// demotion for pairwise capture hostility checks (M33).
    fire_pairs: BTreeMap<(CanonicalId, u32), BTreeSet<(ObjId, ObjId)>>,
    fire_pair_order: std::collections::VecDeque<(CanonicalId, u32)>,
    /// Private per-field CSPRNG seeds (`P2-TSC-12`), populated at admission/resume from the
    /// arena's private seed and never exposed to players.
    seeds: BTreeMap<CanonicalId, u64>,
}

/// Maximum number of recent `(site, ordinal)` fields retained in RAM for pairwise fire attribution.
const MAX_FIRE_PAIR_FIELDS: usize = 64;

impl FieldBook {
    /// **The next task key** (RAM only): `u64::MAX`, then one less each time. The OOC centre
    /// counts its matches up from one, so the two never meet, and the field never takes a
    /// match's number (D-23-10).
    pub(crate) fn next_task(&mut self) -> MatchId {
        self.issued = self.issued.saturating_add(1);
        MatchId(u64::MAX.saturating_sub(self.issued.saturating_sub(1)))
    }

    /// The sites being closed (the `close` offer's fixed list).
    pub fn closing(&self) -> impl Iterator<Item = &CanonicalId> {
        self.closing.iter()
    }

    /// The field running on `site`.
    #[must_use]
    pub(crate) fn hosted(&self, site: &CanonicalId) -> Option<&Hosted> {
        self.live.get(site)
    }

    /// Run `live` with no arena behind it: for a test that only reads who stands in the field.
    #[cfg(test)]
    pub(crate) fn host_for_test(&mut self, live: FieldLive) {
        let task = self.next_task();
        self.live
            .insert(live.field.site.clone(), Hosted { task, live });
    }

    /// **The host sent `by`'s book a mark on `of`** in `site`'s field, `None` for a clear.
    pub(crate) fn note_mark(
        &mut self,
        site: &CanonicalId,
        (by, of): (PartyId, PartyId),
        mark: Option<Mark>,
    ) {
        let marks = self.marks.entry(site.clone()).or_default();
        match mark {
            Some(mark) => marks.insert((by, of), mark),
            None => marks.remove(&(by, of)),
        };
    }

    /// **The mark `by`'s book holds on `of`** in `site`'s field: the last one sent, else the standing
    /// Hostile that a party which joined since brought with it.
    pub(crate) fn mark_of(&self, site: &CanonicalId, (by, of): (PartyId, PartyId)) -> Option<Mark> {
        let sent = self.marks.get(site).and_then(|marks| marks.get(&(by, of)));
        let standing = || {
            let live = &self.hosted(site)?.live;
            live.stands_hostile(by, of).then_some(Mark::Hostile)
        };
        sent.copied().or_else(standing)
    }

    /// The site whose field runs on task `task`.
    #[must_use]
    pub(crate) fn site_of_task(&self, task: MatchId) -> Option<&CanonicalId> {
        self.live
            .iter()
            .find(|(_, hosted)| hosted.task == task)
            .map(|(site, _)| site)
    }

    /// Every running field, by site.
    pub(crate) fn running(&self) -> impl Iterator<Item = (&CanonicalId, &Hosted)> {
        self.live.iter()
    }

    /// The last snapshot the world holds for `site`'s field.
    #[must_use]
    pub(crate) fn snapshot(&self, site: &CanonicalId) -> Option<&serde_json::Value> {
        self.snapshots.get(site)
    }

    /// Forget `site`'s snapshot and its lift check's pace (its field is over).
    pub(crate) fn forget_snapshot(&mut self, site: &CanonicalId) {
        self.snapshots.remove(site);
        self.lift_checked.remove(site);
        self.raider_decoded.remove(site);
    }

    /// Record pairwise fire actors for `(site, ordinal)` in a bounded FIFO map (M33).
    pub(crate) fn record_fire_pairs(
        &mut self,
        site: CanonicalId,
        ordinal: u32,
        pairs: BTreeSet<(ObjId, ObjId)>,
    ) {
        if pairs.is_empty() {
            return;
        }
        let key = (site, ordinal);
        if !self.fire_pairs.contains_key(&key) {
            while self.fire_pair_order.len() >= MAX_FIRE_PAIR_FIELDS {
                if let Some(evicted) = self.fire_pair_order.pop_front() {
                    self.fire_pairs.remove(&evicted);
                }
            }
            self.fire_pair_order.push_back(key.clone());
        }
        self.fire_pairs.entry(key).or_default().extend(pairs);
    }

    /// Whether `a` and `b` exchanged non-voided fire in `(site, ordinal)` (M33).
    #[must_use]
    pub(crate) fn had_fire_pair(
        &self,
        site: &CanonicalId,
        ordinal: u32,
        a: ObjId,
        b: ObjId,
    ) -> bool {
        let pair = (a.min(b), a.max(b));
        self.fire_pairs
            .get(&(site.clone(), ordinal))
            .is_some_and(|pairs| pairs.contains(&pair))
    }

    /// Whether a resume is held for `site` (or the boot is still to decide it).
    #[must_use]
    pub(crate) fn pending(&self, site: &CanonicalId) -> bool {
        self.held.contains_key(site) || self.boot_marks.contains_key(site)
    }

    /// Private CSPRNG seed for `site`'s running field (`P2-TSC-12`).
    #[must_use]
    pub(crate) fn seed_of(&self, site: &CanonicalId) -> Option<u64> {
        self.seeds.get(site).copied()
    }

    /// Record the private CSPRNG seed for `site`'s running field (`P2-TSC-12`).
    pub(crate) fn set_seed(&mut self, site: CanonicalId, seed: u64) {
        self.seeds.insert(site, seed);
    }
}

/// Purge all site-scoped ephemeral RAM structures when a field closes or voids (M32).
pub(crate) fn purge_site_ephemera(ctx: &mut Ctx<'_>, site: &CanonicalId, task: Option<MatchId>) {
    if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
        book.arrivals.remove(site);
        book.launching.remove(site);
        book.relaunch.remove(site);
        book.rejoining.remove(site);
        book.fire.remove(site);
        book.tally.remove(site);
        book.marks.remove(site);
        book.stakes.remove(site);
        book.seeds.remove(site);
        book.forget_snapshot(site);
    }
    if let Some(book) = ctx.w.module_state_mut::<eject::EjectBook>() {
        book.0.retain(|_, pending| pending.site != *site);
    }
    if let Some(book) = ctx.w.module_state_mut::<exit::ExitBook>() {
        book.0.retain(|_, asked| asked.site != *site || asked.out);
    }
    if let Some(owed) = ctx.w.module_state_mut::<exit::OwedRejoins>() {
        owed.0.remove(site);
    }
    if let Some(task) = task
        && let Some(destroyed) = ctx.w.module_state_mut::<boarding::Destroyed>()
    {
        destroyed.0.remove(&task);
    }
    if let Some(boarding) = ctx.w.module_state_mut::<boarding::Boarding>() {
        boarding.0.retain(|_, board| board.site != *site);
    }
    known::forget(ctx, site);
}

/// **Whether task `task` is a field's**, and so not a match's (the bridge's one branch).
#[must_use]
pub fn hosts(w: &World, task: MatchId) -> bool {
    w.module_state::<FieldBook>()
        .is_some_and(|book| book.site_of_task(task).is_some())
}

/// **The field open on the site `unit` stands in**, as its site, when a field holds it.
#[must_use]
pub fn field_of_unit(w: &World, unit: ObjId) -> Option<CanonicalId> {
    let mark = mush_sim::deployed::mark_of(w, unit)?;
    let field = mark.field.as_ref()?;
    CanonicalId::new(field.site.as_str()).ok()
}

/// **The live record of the field running on `site`** (doc 32 cut CF.6: what CF.7 and the
/// stories read to name a party), when one runs.
#[must_use]
pub fn live_on(w: &World, site: &CanonicalId) -> Option<FieldLive> {
    w.module_state::<FieldBook>()?
        .hosted(site)
        .map(|hosted| hosted.live.clone())
}

/// **The last snapshot the world holds of the field running on `site`** (doc 45 unit AP.3:
/// what a story reads to know which word a resume starts from), when one runs and has saved.
#[must_use]
pub fn snapshot_on(w: &World, site: &CanonicalId) -> Option<serde_json::Value> {
    w.module_state::<FieldBook>()?.snapshot(site).cloned()
}

/// The `[tacsim.field]` the server runs under.
#[must_use]
pub(crate) fn config(w: &World) -> crate::config::FieldConfig {
    w.module_state::<crate::TacsimStore>()
        .map(|store| store.config().field)
        .unwrap_or_default()
}

/// One line to everyone on the site's ground or aboard a hull settled on its pad — a physical
/// fact anyone there observes, never who marked whom (Q-CF-7). Said, never queued: a character
/// who is not connected does not hear it. What an absent player is owed of a field is
/// [`notice`]'s.
pub(crate) fn tell_site(ctx: &mut Ctx<'_>, site: &CanonicalId, text: &str) {
    for who in site_audience(ctx, site) {
        ctx.out.sys_to_actor(who, "tacsim.field", text.to_owned());
    }
}

/// **Who [`tell_site`] tells**: whoever sits in a unit on the site's ground, and the operators of
/// rigs out on the site, wherever they stand.
pub(crate) fn site_audience(
    reads: &impl crate::port_tick::Reads,
    site: &CanonicalId,
) -> BTreeSet<ObjId> {
    let w = reads.world();
    let mut seen: BTreeSet<ObjId> = BTreeSet::new();
    if let Some(domain) = parties::site_domain(w, site) {
        for unit in parties::on_ground(w, domain) {
            if let Some((pilot, _)) = parties::seated(w, unit) {
                seen.insert(pilot);
            }
        }
    }
    // The operators of rigs out on the site, wherever they stand.
    if let Some(handles) = w.module_state::<crate::port::families::PortHandles>() {
        for rig in crate::surface::act::world_rigs(w) {
            let key = crate::surface::excursion::RigKey(rig);
            if let Some(out) = reads
                .record(&handles.families.excursions, &key)
                .ok()
                .flatten()
                .and_then(|record| record.excursion.as_ref())
                .filter(|out| &out.site == site)
            {
                seen.insert(out.operator);
            }
        }
    }
    seen
}

/// **The field host's registration**: its RAM book, `+field`, its tick and the clock observer.
///
/// # Errors
///
/// A registration the registrar refused.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.state(FieldBook::default());
    reg.state(admit::OwedCloses::default());
    reg.state(close::OwedUnplaces::default());
    reg.state(close::OwedSetDowns::default());
    reg.state(known::Sightings::default());
    reg.state(exit::ExitBook::default());
    reg.state(exit::OwedExits::default());
    // Doc 40 (the 38b review's F-15): the exits the host owes the record struck.
    reg.state(exit::OwedRejoins::default());
    // Doc 40 (the ramp exit's boarding window, player hulls): the hulls out at a ramp and the
    // units each field's kernel named destroyed.
    reg.state(boarding::Boarding::default());
    reg.state(boarding::Destroyed::default());
    reg.state(crew::CrewBook::default());
    // Doc 42 cut CR.1 (Q-42-26): the hired NPCs' exits owed to their rosters.
    reg.state(crew::NpcExits::default());
    // Doc 42 cut CR.4: the ejects asked of running fields, awaiting the arena's read.
    reg.state(eject::EjectBook::default());
    // Doc 42 cut CR.0 (Q-42-2): a captive's exits, and an ejectee's, are refused.
    reg.hook(mush_core::HookPoint::MoveAttempt, Arc::new(crew::HeldGate));
    reg.state(orders::Offered::default());
    // Doc 40 cut FR.5 (Q-40-5): the orders a damaged carrier relay holds back.
    reg.state(orders::RelayLate::default());
    reg.state(home::Asked::default());
    reg.state(absent::Minding::default());
    // Doc 45 unit AP.3: what this boot's host has told each field's arena of its units'
    // postures.
    reg.state(posture::Told::default());
    // Doc 45 cut AP.5 (Q-45-1): when each player's link was lost, so a field that opens around
    // a link-dead player's unit runs their five minutes from the loss.
    reg.state(admit::LinksLost::default());
    reg.hook(mush_core::HookPoint::Connected, Arc::new(admit::LinkWatch));
    reg.hook(mush_core::HookPoint::Linkdead, Arc::new(admit::LinkWatch));
    reg.hook(
        mush_core::HookPoint::Disconnected,
        Arc::new(admit::LinkWatch),
    );
    // Doc 45 cut AP.2 (Q-45-20): a friendly-fire void offered to a leader who was away runs from
    // their return.
    reg.state(standing::Returned::default());
    reg.hook(
        mush_core::HookPoint::Connected,
        Arc::new(standing::LeaderReturns),
    );
    // Doc 23 cut S.4b-T (D-23-19): the earned-contacts index this host feeds and the quirk
    // claim reads.
    reg.state(crate::minds::earned_contacts::EarnedContacts::default());
    // `+field` submits the host's authoritative action: the cockpit's command lane, then the
    // module's own default restored for whatever registers after.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: FIELD_VERB.into(),
            switches: commands::SWITCHES.iter().map(|s| (*s).into()).collect(),
            shape: ArgShape::Raw,
            help: commands::HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(commands::command),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // Staff seed a fixture raider (doc 32 cut CF.6, Q-CF-44): a world write, post-image.
    reg.command(raiders::spec(), Arc::new(raiders::command))?;
    reg.tick(
        FIELD_TICK,
        TickCadence::Coarse(FIELD_TICK_PERIOD),
        Arc::new(admit::tick),
    )?;
    reg.subscribe(
        mush_core::module::WorldEventKind::WorldClockResumed,
        Arc::new(boot::on_resumed),
    );
    Ok(())
}

/// **The black box log of task `task`**, when it is a field's: `field.<site>.<ordinal>.<segment>`.
#[must_use]
pub fn log_of_task(w: &World, task: MatchId) -> Option<String> {
    let book = w.module_state::<FieldBook>()?;
    let site = book.site_of_task(task)?;
    book.hosted(site).map(|hosted| hosted.live.log_id())
}

/// **A field's snapshot** (the bridge's branch; Q-CF-34): the document beside the live record,
/// the live record's moment moved to it, and the RAM copy the void rule demotes from.
pub(crate) fn on_snapshot(ctx: &mut Ctx<'_>, task: MatchId, snapshot: Arc<crate::arena::Snapshot>) {
    let at_ms = snapshot.at_ms;
    let document = Arc::try_unwrap(snapshot).map_or_else(
        |shared| shared.document.clone(),
        |snapshot| snapshot.document,
    );
    let Some(book) = ctx.w.module_state_mut::<FieldBook>() else {
        return;
    };
    let Some(site) = book.site_of_task(task).cloned() else {
        return;
    };
    book.snapshots.insert(site.clone(), document.clone());
    book.raider_decoded.remove(&site);
    // Doc 32 §15 (the review's CF-6): the opening shot as it stands at this snapshot, so a
    // resume that rewinds to it owes the shot again if it had not left yet.
    let fire = book.fire.get(&site).cloned();
    // Doc 40 cut FR.2 (Q-40-15): the fire tally as it stands at this snapshot.
    let tally = standing::rows(book.tally.get(&site));
    // Doc 45 cut AP.1: the opening pulse's snapshot is the field's first.
    let opening = book
        .live
        .get(&site)
        .is_some_and(|hosted| hosted.live.at_ms == 0 && hosted.live.segment == 1);
    let live = book.live.get_mut(&site).map(|hosted| {
        hosted.live.at_ms = at_ms;
        hosted.live.fire = fire;
        hosted.live.tally = tally;
        hosted.live.clone()
    });
    if let Some(registry) = ctx
        .w
        .module_state_mut::<crate::arena_bridge::ArenaRegistry>()
    {
        registry.note_snapshot(task, at_ms);
    }
    record::write_snapshot(ctx, &site, document);
    if let Some(live) = live {
        record::write_live(ctx, &live);
    }
    // Doc 45 cut AP.1 (Q-45-17): every player with a unit or a carrier in the field is told it
    // opened, connected or not; a unit that joined since the last snapshot brings its players.
    notice::fold(ctx, &site, opening);
    // Doc 36 cut GC.0: a raider's carrier whose hulls are all aboard or down lifts.
    raiders::lift_check_paced(ctx, &site, at_ms);
}

/// **One pulse's frames of a field** (the bridge's branch; Q-CF-14): a fire order whose
/// shooter's sensors now hold a contact on the target's cell locks it and fires the shooter's
/// first loaded weapon, through the pilot's own seat; past [`FIRE_WINDOW_MS`] it lapses.
pub(crate) fn on_frames(
    ctx: &mut Ctx<'_>,
    task: MatchId,
    frames: &[(ObjId, crate::arena::step::Frame)],
    now_ms: i64,
) {
    // Doc 32 cut CF.4 (Q-CF-28): what each party's seated units hold on the ground.
    known::note(ctx, task, frames);
    // Doc 32 cut CF.5 (Q-CF-38): a control-section kill incapacitates its pilot at once.
    crew::on_frames(ctx, frames);
    let Some((site, pending)) = ctx.w.module_state::<FieldBook>().and_then(|book| {
        let site = book.site_of_task(task)?.clone();
        let pending = book.fire.get(&site)?.clone();
        Some((site, pending))
    }) else {
        return;
    };
    if now_ms > pending.until_ms {
        if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
            book.fire.remove(&site);
        }
        ctx.out.sys_to_actor(
            pending.pilot,
            "tacsim.field",
            "Your fire order lapsed: your sensors never held the target, and the shot never left the barrel.".to_owned(),
        );
        return;
    }
    let Some(frame) = frames
        .iter()
        .find(|(pilot, frame)| *pilot == pending.pilot && frame.unit == pending.shooter)
        .map(|(_, frame)| frame)
    else {
        return;
    };
    let near = |cell: Option<(u16, u16)>| {
        cell.is_some_and(|(x, y)| {
            x.abs_diff(pending.target_cell.0) <= 2 && y.abs_diff(pending.target_cell.1) <= 2
        })
    };
    let Some(contact) = frame.contacts.iter().find(|contact| near(contact.cell)) else {
        return;
    };
    let weapon = frame
        .weapons
        .iter()
        .find(|weapon| weapon.rounds > 0)
        .map(|weapon| weapon.id.clone());
    if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
        book.fire.remove(&site);
    }
    let lock = crate::arena::intents::IntentKind::Lock {
        contact: contact.id,
    };
    if crate::arena_bridge::forward_intent(ctx, pending.pilot, pending.shooter, lock).is_err() {
        return;
    }
    if let Some(weapon) = weapon {
        let fire = crate::arena::intents::IntentKind::Fire { weapon, slot: None };
        let _ = crate::arena_bridge::forward_intent(ctx, pending.pilot, pending.shooter, fire);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn m32_purge_site_ephemera_clears_transit_sets_eject_unfinished_exit_and_destroyed() {
        let mut tw = mush_testkit::TestWorld::with_modules(vec![Box::new(
            crate::TacsimRuleset::with_config(crate::TacsimConfig {
                enabled: true,
                ..crate::TacsimConfig::default()
            }),
        )]);
        let site = CanonicalId::new("ahuna_flank").expect("site");
        let other_site = CanonicalId::new("urvara_reach").expect("other site");
        let task = MatchId(9001);
        let other_task = MatchId(9002);

        {
            let fb = tw
                .world_mut()
                .module_state_mut::<FieldBook>()
                .expect("field book");
            fb.arrivals
                .entry(site.clone())
                .or_default()
                .insert(ObjId(10));
            fb.launching
                .entry(site.clone())
                .or_default()
                .insert(ObjId(11));
            fb.relaunch
                .entry(site.clone())
                .or_default()
                .insert(ObjId(12));
            fb.rejoining
                .entry(site.clone())
                .or_default()
                .insert(ObjId(13));
            fb.rejoining
                .entry(other_site.clone())
                .or_default()
                .insert(ObjId(14));
        }
        {
            let ejects = tw
                .world_mut()
                .module_state_mut::<eject::EjectBook>()
                .expect("ejects");
            ejects.0.insert(
                ObjId(20),
                eject::PendingEject {
                    pilot: ObjId(21),
                    site: site.clone(),
                },
            );
            ejects.0.insert(
                ObjId(22),
                eject::PendingEject {
                    pilot: ObjId(23),
                    site: other_site.clone(),
                },
            );
        }
        {
            let exits = tw
                .world_mut()
                .module_state_mut::<exit::ExitBook>()
                .expect("exits");
            exits.0.insert(
                ObjId(30),
                exit::Exiting {
                    requester: ObjId(31),
                    site: site.clone(),
                    then: exit::Then::Raider,
                    out: false,
                    carrier: None,
                    quiet: false,
                },
            );
            exits.0.insert(
                ObjId(32),
                exit::Exiting {
                    requester: ObjId(33),
                    site: site.clone(),
                    then: exit::Then::Raider,
                    out: true,
                    carrier: None,
                    quiet: false,
                },
            );
            exits.0.insert(
                ObjId(34),
                exit::Exiting {
                    requester: ObjId(35),
                    site: other_site.clone(),
                    then: exit::Then::Raider,
                    out: false,
                    carrier: None,
                    quiet: false,
                },
            );
        }
        {
            let rejoins = tw
                .world_mut()
                .module_state_mut::<exit::OwedRejoins>()
                .expect("rejoins");
            rejoins
                .0
                .entry(site.clone())
                .or_default()
                .insert(ObjId(40), ObjId(41));
        }
        {
            let destroyed = tw
                .world_mut()
                .module_state_mut::<boarding::Destroyed>()
                .expect("destroyed");
            destroyed.0.entry(task).or_default().insert(ObjId(50));
            destroyed.0.entry(other_task).or_default().insert(ObjId(51));
        }
        {
            let boarding_book = tw
                .world_mut()
                .module_state_mut::<boarding::Boarding>()
                .expect("boarding");
            boarding_book.0.insert(
                ObjId(60),
                boarding::Board {
                    site: site.clone(),
                    carrier: ObjId(61),
                    requester: ObjId(62),
                    then: exit::Then::Rig {
                        slot: 1,
                        quiet: false,
                    },
                },
            );
        }

        let mut out = mush_core::Outbox::new();
        {
            let engine = tw.engine_mut();
            let mut ctx = Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: Default::default(),
                args: Default::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(crate::NS.into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            purge_site_ephemera(&mut ctx, &site, Some(task));
        }

        let fb = tw.world().module_state::<FieldBook>().expect("field book");
        assert!(!fb.arrivals.contains_key(&site));
        assert!(!fb.launching.contains_key(&site));
        assert!(!fb.relaunch.contains_key(&site));
        assert!(!fb.rejoining.contains_key(&site));
        assert!(fb.rejoining.contains_key(&other_site));

        let ejects = tw
            .world()
            .module_state::<eject::EjectBook>()
            .expect("ejects");
        assert!(!ejects.0.contains_key(&ObjId(20)));
        assert!(ejects.0.contains_key(&ObjId(22)));

        let exits = tw.world().module_state::<exit::ExitBook>().expect("exits");
        assert!(
            !exits.0.contains_key(&ObjId(30)),
            "unfinished withdraw must be purged on close"
        );
        assert!(
            exits.0.contains_key(&ObjId(32)),
            "already-out exit stays for exit::tick continuation"
        );
        assert!(exits.0.contains_key(&ObjId(34)));

        let rejoins = tw
            .world()
            .module_state::<exit::OwedRejoins>()
            .expect("rejoins");
        assert!(!rejoins.0.contains_key(&site));

        let destroyed = tw
            .world()
            .module_state::<boarding::Destroyed>()
            .expect("destroyed");
        assert!(!destroyed.0.contains_key(&task));
        assert!(destroyed.0.contains_key(&other_task));

        let boarding_book = tw
            .world()
            .module_state::<boarding::Boarding>()
            .expect("boarding");
        assert!(!boarding_book.0.contains_key(&ObjId(60)));
    }
}
