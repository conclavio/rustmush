//! **The `@tacsim` surface** (B4, B6; §3.1's command list).
//!
//! One primary verb, entered in the pinned rule-1 allowlist in the same commit
//! (08i §4). Three switches: `pack`, `seed`, `pin` — and since E7r1 `time`, and
//! doc 18 cut IC3 `port` (the staff readiness report).
//!
//! # Disclosure
//!
//! *A rules pack is public; a campaign-seed pack is staff's.* A non-staff viewer
//! asking about a seed pack gets [`NO_SUCH_PACK`] — **byte-identical** to the answer
//! for an id that was never published — so `@tacsim/pack show` is not a pack-existence
//! oracle (§3.1's review item, 08c §6.2 D1). Every refusal in this module is **one
//! message** through the ordinary error renderer.
//!
//! **`list` is the switch that needed the care** (independent verify B2, correcting
//! this block's earlier "at every switch … none of them branches on how much the viewer
//! already knows"). `list` renders *rows*, not a refusal, so hiding is not enough: the
//! page marker used to be pushed on records **visited**, ahead of the visibility
//! filter, and it was an oracle twice over. A server loading 33 campaign-seed packs and
//! no rules pack answered a non-staff viewer *"more than 32 packs are loaded"* where an
//! empty server answered *"No packs are loaded."*; and because the visit budget is a
//! fixed [`crate::store::PACK_PAGE`], a viewer who saw the marker could subtract the
//! rendered rows from it and learn exactly how many packs inside the window were
//! hidden. The **work** is still bounded on records visited (D-LBK-5 is right); the
//! **marker** is now bounded on records the viewer may *see*, so a full window of
//! invisible packs is byte-identical to an empty server and a rendered row count is
//! indistinguishable from a smaller server's.
//!
//! # Bounds
//!
//! Every switch that can render more than one row is paged at
//! [`crate::store::PACK_PAGE`], and the page is taken on records **visited**, not
//! matched (D-LBK-5), so a viewer who may see none of them still pays exactly one page
//! of work:
//!
//! | switch | bound |
//! |---|---|
//! | `@tacsim/pack list` | `PACK_PAGE` records visited; the marker on records viewable |
//! | `@tacsim/pack show` | three header rows plus `PACK_PAGE` entries, with a cursor to continue (B3 — it used to render all `MAX_PACK_ENTRIES` of them, 515 messages per non-staff command) |
//! | `@tacsim/pack verify` | **staff-only** and `PACK_PAGE` records visited (B1 — it used to be `require_enabled` alone and unpaged, so any player could make the world's single writer canonically re-encode and SHA-256 up to `MAX_CONFIGURED_PACKS` × `MAX_PACK_BYTES` = 32 MiB, synchronously, at command rate) |
//! | `@tacsim/pin list` | `PACK_PAGE` records visited |
//!
//! `mush-core`'s `Outbox` carries no per-command message cap to fall back on, so an
//! unpaged loop here is the whole bound.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{ArgShape, CanonicalId, CmdError, CommandSpec, Ctx, ObjId, World};
use smol_str::SmolStr;

use crate::ephemeris::AU_KM;
use crate::pack::{PackEntry, PackKind};
use crate::record::PinRecord;
use crate::seed::{self, SeedError};
use crate::sky::{Sky, epoch_date};
use crate::store::{MAX_PINS, PACK_PAGE, TacsimStore, del_pin, persist_meta, put_pin};

/// The one existence-hiding refusal. Identical for "never published", "not loaded"
/// and "a seed pack you may not see".
pub const NO_SUCH_PACK: &str = "No such pack.";

/// What an `enabled = false` server answers. The verbs still register (E5c
/// deviation 1): a disabled layer refuses out loud rather than hiding a verb.
pub const NOT_ENABLED: &str = "TacSim is not enabled on this server.";

/// Register the one TacSim verb.
///
/// # Errors
///
/// [`ModError`] if the name is already taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    crate::port::passenger::register(reg)?;
    crate::quest::register(reg)?;
    // Before the marks, so that a person is there before the mark over them.
    crate::people::register(reg)?;
    crate::marks::register(reg)?;
    crate::time_skip::register(reg)?;
    // Like +ship and +tv, the primary verb takes the ceiling class of its switches:
    // /tv submits a staff recovery; the existing content and time switches keep their lanes.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.state(crate::port::survey::AttachmentCandidate::default());
    reg.command(
        CommandSpec {
            name: "@tacsim".into(),
            shape: ArgShape::EqPair,
            switches: ["pack", "seed", "pin", "time", "port", "tv", "site"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: "@tacsim/pack list                   every rules pack this server loads.\n\
                   @tacsim/pack show <id>[@<version>] [<from-entry>]\n\
                   \x20                                 one pack: its digest, its dependencies \
                   and a page of its entries, continuing from <from-entry> when the last page \
                   said there were more. A campaign-seed pack is staff-only and answers \"No such \
                   pack.\" to everyone else — the same answer an unknown id gets.\n\
                   @tacsim/pack verify [<id>[@<version>]]\n\
                   \x20                                 (staff) re-verify the loaded bytes' \
                   digests against the ledger row each version was published under. It re-reads \
                   no file: a pack whose declared digest did not match its content was refused at \
                   boot, naming the file.\n\
                   @tacsim/seed <pack>[@<version>] [dry|commit]    (staff) apply a campaign-seed pack through the content latch; a newer version updates it in place. \
                   `dry` writes nothing and lists every planned object; `commit` applies it, and \
                   a second commit is a HIT that writes nothing.\n\
                   @tacsim/pin <subject>=<pack>@<version>\n\
                   \x20                                 (staff) pin one subject to one exact pack \
                   version, so publishing a newer version cannot move it. The pack must declare \
                   the subject.\n\
                   @tacsim/pin <subject>=              (staff) remove that subject's pin.\n\
                   @tacsim/pin list                    (staff) every pin this world carries.
                   @tacsim/time show                   the live world-time generation, its rate,                    the generations left, and each subsystem's declared catch-up policy.
                   @tacsim/time rate=<n>               (staff) open ONE new world-time rate                    generation at <n> IC seconds per real second, and announce each subsystem's                    declared policy for it. It is one attributed act on the kernel's own                    timeline: no second timeline is created and no earlier fact is reinterpreted.
                   @tacsim/time skip=<span> [go]       (staff) let the clock run ahead, one IC hour a real second, and then go on at its usual rate. <span> is waiting time to save (90m, 6h, 2d) or game time (12 ic hours, 6 ic days), at most 30 IC days. Without `go` it only says what would happen: what comes due, and what runs out for players. It does not begin while a player is in a field, an encounter in space or a match, or while an escort is under way, and it ends when one of these begins.\n\
                   @tacsim/time skip=stop              (staff) end the skip where the clock is.\n\
                   @tacsim/time freeze|resume          (staff) stop the clock, and let it go on from there.
                   @tacsim/port status                 (staff) the port readiness report: every binding the port entries made — rooms, domains, orgs, accounts and capital — with the lane, the sky and the world rate.
                   @tacsim/port clear #<hull>          (staff) stand down a program hull's filed clearance whose launch is held: the pending passage is cleared, its burn sequence kept, the ticket (if burned) kept as the record; nothing is refunded and the pilot is told.\n\
                   @tacsim/port seed <port> <design> <mark>=org:<organization>\n\
                   \x20                                 (staff) commission one ship of <design> for an organization (a House) at <port> under the fresh <mark>: the port's next fires lay her up, dock her and title her to it on its root scope. A member granted unit.deploy there may take her out.\n\
                   @tacsim/port haulers <port> [on|off]\n\
                   \x20                                 (staff) a hauling house's hulls, their trips and why each waits; `off` lays it up (what is under way docks and no new trip is planned), `on` opens it again.\n\
                   @tacsim/port arm [on|off]           (staff) the Freeport arm: the Isidis tank farm's level, its posts and its month's spend; `off` lays it up (it posts nothing more and what it posted runs on), `on` opens it again.\n\
                   @tacsim/tv close #<rig>             (staff) stop a rig's work and clear its plan and queued unload in place.\n\
                   @tacsim/tv home #<rig>              (staff) stop work and bring a stranded rig into its assigned hull's bay, preserving its hopper.\n\
                   @tacsim/tv home #<rig> #<hull>      (staff) bring a rig whose excursion staff closed with it out into another hull settled on its site, preserving its hopper and its lease.\n\
                   @tacsim/tv unload #<rig>            (staff) transfer the whole hopper into its docked hull's hold, if it fits.\n\
                   @tacsim/site <site>                 (staff) a site's record: the field open or the last one, the units left on its ground and the objects lying there.\n\
                   @tacsim/site <site> leave #<unit> casualty|wreck <x>,<y>\n\
                   \x20                                 (staff fixture) index a unit as left on the ground at a cell.\n\
                   @tacsim/site <site> drop crate <qty> <good> <x>,<y>\n\
                   @tacsim/site <site> drop remains <x>,<y> [<kg>]\n\
                   \x20                                 (staff fixture) leave a crate or remains on the ground.\n\
                   @tacsim/site <site> take #<unit>    (staff fixture) take a unit off the record.\n\
                   @tacsim/site <site> remove <n>      (staff fixture) take an object off the ground.\n\
                   @tacsim/site <site> promote|demote  (staff fixture) flag the site promoted — a field with no field host behind it, every surface act there refused — or clear the flag."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(tacsim_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- E7r1: R2 — `@corridor`, a ReadOnly group of its own (10b §15.1 item 7) ----
    //
    // K8.5: the class is declared **before** the `reg.command` it applies to, and the
    // module default is restored immediately after, so a later registration in this
    // crate keeps `LegacyPostImage`. Every switch is a pure read of the materialized
    // route projection: no document, no post, no submission.
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: "@corridor".into(),
            shape: ArgShape::EqPair,
            switches: ["show", "rules", "domain"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: "@corridor/show <route>              one corridor: its endpoints, its legs and                    their unladen times, and who holds it. Pack-authored navigation data is                    public, deliberately: a corridor is a road, not a secret.
                   @corridor/rules <route>             the corridor's authored hazard bands and                    interdiction thresholds, leg by leg.
                   @corridor/domain <route>            which of the corridor's legs an                    interception can promote at, from the pack's own interdiction thresholds and                    domain host bindings. It never names a live domain: which domains are                    standing up is staff's (`@domain`).
                   An unobserved corridor and one that was never authored answer the same line."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(corridor_cmd),
    )?;
    // Doc 39 cut IN.11: `@industry/census`, a staff read of the matter census.
    reg.command(
        CommandSpec {
            name: "@industry".into(),
            shape: ArgShape::Raw,
            switches: ["census"].iter().copied().map(SmolStr::new).collect(),
            help: "@industry/census                    (staff) the matter census, kilograms: \
                   the chain's sources (opened deposits, the stock clerk's mints, remains \
                   scrap's alloys), its holdings (pools, lots, bales) and its sinks (work \
                   orders' losses, mills', the parts built into hulls and fitted by the bay, the \
                   bale kilograms repairs consumed, the propellant and provisions burns spent, \
                   the munitions rearms loaded, what consumers used up) on one \
                   tacsim.matter_census line, then one tacsim.matter_build line a commission. \
                   It counts the chain's goods and the volatiles, ice ore, propellant, \
                   provisions and munitions. Its balance holds still across any window in \
                   which nothing else makes or destroys matter.\n\
                   @industry/census <good>             (staff) and one tacsim.matter_lot line a \
                   lot of that good: its vault, the vault's name and owner."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::census::census_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // Doc 48 cut EX.1b: `+locker`, a player's locker at the venue they stand in.
    reg.command(
        crate::port::locker::locker_spec(),
        Arc::new(crate::port::locker::locker_cmd),
    )?;
    // ---- Doc 18 cut IC3 (§4.1): `+credit`, a ReadOnly group of its own ----
    //
    // The `@corridor` bracket's pattern: the class is declared before the
    // `reg.command` and the module default restored right after. A pure read of
    // the actor's own account in the economy snapshot: no document, no post, no
    // submission, and no argument, so it reads no other account.
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: crate::port::credit::CREDIT_VERB.into(),
            shape: ArgShape::None,
            help: crate::port::credit::CREDIT_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::credit::credit_cmd),
    )?;
    // ---- Doc 19 cut A.3 (§5): `+chart`, a pure read of the sky and the planner ----
    //
    // In the same ReadOnly bracket as `+credit`: no document, no post, no
    // submission; a scan of `plan_passage` over the next IC year at most.
    reg.command(
        CommandSpec {
            name: crate::port::chart::CHART_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["body", "map", "ground"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::chart::CHART_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::chart::chart_cmd),
    )?;
    // ---- Doc 20 cut SM.10 (§9; reviewer F5): `+registry <site>`, a pure read ----
    //
    // In the same ReadOnly bracket as `+credit` and `+chart`: a read of the site's sixteen
    // `tacsim.claims` records — no document, no post, no submission.
    reg.command(
        CommandSpec {
            name: crate::port::claims::REGISTRY_VERB.into(),
            shape: ArgShape::Raw,
            help: crate::port::claims::REGISTRY_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::claims::registry_cmd),
    )?;
    // ---- Doc 50 unit LW.4 (Q-50-40, Q-50-70): `+record`, a pure read ----
    //
    // In the same ReadOnly bracket: the actor's own offense records, their fines' obligations,
    // standing, receipts and impounds; no document, no post, no submission.
    reg.command(
        crate::port::record::record_spec(),
        Arc::new(crate::port::record::record_cmd),
    )?;
    // ---- Doc 50 cut OP.7 (Q-50-30): `+operation`, a pure read ----
    //
    // In the same ReadOnly bracket: the operation through the frame's seam, the two clocks, the
    // tank farm's reading and the arm's job records; no document, no post, no submission.
    reg.command(
        crate::op_page::operation_spec(),
        Arc::new(crate::op_page::operation_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- Doc 18 cut IC6 (§4.1, §4.2; D-18-23, D-18-34): `+coop` and `+ship` ----
    //
    // Under the module's `LegacyPostImage` class (lead ruling L12: a class is
    // per verb, and each verb carries a writing switch). `+coop` and
    // `+coop/statement` are pure reads; its writing switches are `enrol`,
    // `buyout` and `release` (doc 18 cut IC13), and `@coop/revoke` is staff's.
    // `+coop/enrol` is ONE command and ONE batch through the economy's own API
    // (account, lease, stake, vault) plus tacsim's one enrolment document and the
    // hull's rename. `+ship` and
    // `+ship/hold` are pure reads; `+ship/board` and `+ship/leave` are
    // placement verbs through mush-sim (leave also writes the last-port
    // marker). None submits anything authoritative. (`+ship` moved to its own
    // bracket below in doc 18 cut IC9.)
    reg.command(
        CommandSpec {
            name: crate::port::coop::COOP_VERB.into(),
            shape: ArgShape::Raw,
            // Doc 20 cut SM.3a: `refit` re-binds a chartered hull's unit through
            // `mush_tactics::module::refit_unit` and writes nothing else.
            switches: ["enroll", "statement", "buyout", "release", "refit"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            // US spelling is canonical; the British `/enrol` stays an alias so
            // nothing that already types it breaks.
            switch_aliases: vec![("enrol".into(), "enroll".into())],
            help: crate::port::coop::COOP_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::coop::coop_cmd),
    )?;
    // ---- Doc 20 cut SM.3a (§4.3, Q-20-6, Q-20-8) and cut SM.3b (§8, §10; D-20-6/7/11):
    // `+tv`, `+tv/lease` and the rig acts, Authoritative ----
    //
    // `+tv` is a pure read; `/lease` at Occator's counter is economy API writes (the lease
    // offered and accepted, one public post of the term fee and an engine-owned
    // `tacsim.tv.deposit` hold), one `tacsim:tvlease:<lease>` document and one mush-sim
    // placement. Doc 20 cut SM.3b (decision 20, SM.3a's own note): `+tv/<n>
    // launch|recover|dump go` stages exactly one `tacsim_surface_act` submission as the
    // operator, so the verb takes the `Authoritative` class by `+ship`'s ceiling rule (one
    // primary verb takes the ceiling class of its switches; `/lease`'s economy writes ride
    // the same lane, the `+ship/board` precedent). The class is declared before the
    // `reg.command` and the module default restored right after. The slot switches are
    // `/1`…`/4` (`MAX_BAY_ITEMS`), then the act switches. Doc 20 cut SM.4a: `/scan` (`/survey`)
    // and `/sound [quiet]` go stage exactly one `tacsim_surface_act`; `/forget … go` stages
    // exactly one `tacsim_chart_forget`; `/quiet` writes one `tacsim:tvpref:` document (the
    // `/lease` precedent) — all in the same bracket. Doc 20 cut SM.4b: `/drive … go` writes
    // one RAM drive order (tacsim's own module slot, the `RigPointer` precedent) and stages
    // exactly one `tacsim_surface_act` with `act drive`; `/recover` from afar carries its leg in
    // the same one act; `/map` is a pure read. Doc 20 cut SM.7: `/mine … go` (alias `/drill`)
    // writes one RAM act order (SM.4b's slot, generalised) and stages exactly one
    // `tacsim_surface_act` with `act mine`; `/mine stop` stages exactly one with `act mine_stop`.
    // Doc 20 cut SM.8: `/unload [<t>] go` writes one RAM act order (the same slot) and stages
    // exactly one `tacsim_surface_act` with `act unload`; a recover's queued unload is the
    // surface tick's start, as the operator. Doc 20 cut SM.11: `/plan <list> go` writes one RAM
    // act order (the same slot) and stages exactly one `tacsim_surface_act` with `act plan_file`;
    // `/plan clear` stages one with `act plan_clear` or `plan_strike`; `/plan show` (and the
    // `/plan/show` switch form) is a pure read; a plan's steps, its end and the idle return are
    // the surface tick's starts, as the author or the operator.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: crate::port::tv::TV_VERB.into(),
            shape: ArgShape::Raw,
            switches: crate::port::tv::SLOT_SWITCHES
                .iter()
                .copied()
                .chain([
                    "lease",
                    "launch",
                    "recover",
                    "dump",
                    "scan",
                    "survey",
                    "sound",
                    "forget",
                    "quiet",
                    "drive",
                    "map",
                    "mine",
                    "drill",
                    "unload",
                    "plan",
                    "show",
                    "bay",
                    "permissions",
                    "board",
                    "leave",
                ])
                .map(SmolStr::new)
                .collect(),
            help: crate::port::tv::TV_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::tv::tv_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // Doc 36 cut GC.8a: `+bay` — the quote is a read; `/order` and `/cancel` are economy API
    // writes (the fee escrow) and one `tacsim:baywork:` document; `/berth` and `/stow` are one
    // mush-sim placement each beside that document. No authoritative submission, so the
    // legacy post-image lane (its allowlist stanza names the future family).
    reg.command(
        CommandSpec {
            name: crate::port::bay_work::command::BAY_VERB.into(),
            shape: ArgShape::Raw,
            switches: crate::port::bay_work::command::BAY_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::bay_work::command::BAY_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::bay_work::command::bay_cmd),
    )?;
    // ---- Doc 17h cut M8a (§2.5; doc 23 §7, §10): `+hull/box`, a ReadOnly group of its own ----
    //
    // The `@corridor` bracket's pattern: the class is declared before the `reg.command` and the
    // module default restored right after. A pure read of the store's black box tail for a hull
    // the actor holds the title of, is the lessee of, or may read as staff: no document, no
    // post, no submission.
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: crate::surface::hull::HULL_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["box"].iter().copied().map(SmolStr::new).collect(),
            help: crate::surface::hull::HULL_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::surface::hull::hull_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- Doc 20 cut SM.10 (§9; D-20-12): `+claim`, the Registry's mining claims,
    // Authoritative ----
    //
    // `+claim` and `+claim/list` are pure reads; a bare `/stake`, `/renew`, `/release` or
    // `/contest` previews and writes nothing; `go` is the economy's own API (one Public fee
    // contract offered and escrowed by the pilot after a funds check — none for a release),
    // one bounded RAM claim order, and exactly ONE `industry_claim_tenure` submission as the
    // actor, so the verb takes the `Authoritative` class (`+tv`'s rule). The class is declared
    // before the `reg.command` and the module default restored right after.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: crate::port::claims::CLAIM_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["stake", "renew", "release", "contest", "list"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::claims::CLAIM_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::claims::claim_cmd),
    )?;
    // ---- Doc 36 cut GC.6 (Q-36-24 to Q-36-28): `+salvage`, salvage claims, Authoritative ----
    //
    // `+salvage` is a pure read and a bare switch previews; `go` (and `/inspect`) is at most
    // the economy's own API (`/claim`: one salvage-claim contract) and exactly ONE submission
    // of GC.4's `tacsim_surface_tow` (its `claim` op) as the actor: `+claim`'s and `+tv`'s
    // rule, so the verb takes the `Authoritative` class in the same bracket. Doc 41 cut RS.3:
    // `/authorize` on a hull is exactly ONE submission of Org's unit-grant action (the grant
    // `@unitgrant/issue` would make), on a block ONE `claim` op of the tow action. Doc 41 cut
    // RS.5: `/jobs` reads; `/retrieve` and `/accept` preview, and `go` is the economy's own API
    // (one retrieval contract posted and escrowed by the poster, or joined by the acceptor) and
    // one `tacsim:retrieval:` document. RS.6c-2: `/forsale` reads; `/buy` previews, and `go` files
    // one sale contract (the buyout's shape) the house accepts.
    reg.command(
        CommandSpec {
            name: crate::surface::claim::SALVAGE_VERB.into(),
            shape: ArgShape::Raw,
            switches: [
                "claim",
                "contest",
                "report",
                "inspect",
                "authorize",
                "ask",
                "refuse",
                "retrieve",
                "jobs",
                "accept",
                "forsale",
                "buy",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: crate::surface::claim::SALVAGE_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::surface::claim::salvage_cmd),
    )?;
    // ---- Doc 39 cut IN.3 (§4.12; Q-39-28..30): `+works` and `+yard`, Authoritative ----
    //
    // The bare verb and `/quote` read; `/order` is one escrow vault, one booking hold (the
    // economy's own API) and exactly ONE `@wo/draft` submission as the actor; `/deliver` and
    // `/collect` exactly ONE `tacsim_works` goods move; `/cancel` exactly ONE `@wo/cancel`.
    // `+claim`'s rule, so both verbs take the `Authoritative` class in the same bracket.
    reg.command(
        CommandSpec {
            name: crate::port::works::Front::Works.verb().into(),
            shape: ArgShape::Raw,
            switches: crate::port::works::WORKS_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::works::WORKS_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::works::works_cmd),
    )?;
    reg.command(
        CommandSpec {
            name: crate::port::works::Front::Yard.verb().into(),
            shape: ArgShape::Raw,
            switches: crate::port::works::WORKS_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::works::YARD_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::works::yard_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- Doc 41 cut RS.5 (Q-41-13): `+debts`, LegacyPostImage ----
    //
    // `+debts` reads; `/pay <id>` is ONE post through the economy's own API (the debt's
    // amount, the obligation `Satisfied` in the same step).
    reg.command(
        CommandSpec {
            name: "+debts".into(),
            shape: ArgShape::Raw,
            switches: ["pay"].iter().copied().map(SmolStr::new).collect(),
            help: crate::surface::retrieval::DEBTS_USAGE.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::surface::retrieval::debts_cmd),
    )?;
    // Survey acceptance creates an economy offer and queues one authoritative
    // record. Occator funds only a landed record; successful soundings earn it.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    // Doc 48 cut EX.6: `+haul` posts and joins jobs through the economy's API and submits at
    // most one haul leg a command; `+escort` posts and joins jobs, and its host writes the fact.
    reg.command(
        crate::services::haul::haul_spec(),
        Arc::new(crate::services::haul::haul_cmd),
    )?;
    // Doc 50 unit LW.3: the receipts of private sales, the report, and staff's audit.
    reg.command(
        crate::port::law_report::law_spec(),
        Arc::new(crate::port::law_report::law_cmd),
    )?;
    reg.command(
        crate::services::escort::escort_spec(),
        Arc::new(crate::services::escort::escort_cmd),
    )?;
    reg.command(
        CommandSpec {
            name: crate::port::survey::SURVEY_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["accept", "cancel"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::port::survey::SURVEY_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::survey::survey_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- Doc 20 cut SM.5 (§9.1; D-20-12, Q-20-2): `+licence`, the Freeport Registry's
    // prospecting licence ----
    //
    // Under the module's `LegacyPostImage` class: `+licence` and `+licence/show` are
    // pure reads; `/buy` previews and writes nothing; `/buy go` is ONE command through
    // the economy's own API (the pilot's entitlement account opened when absent, one
    // Public fee contract offered, accepted by the pilot and by the Registry) plus
    // tacsim's one `tacsim:licence:<gateway account>` document. No authoritative
    // submission. Accepted from anywhere.
    reg.command(
        CommandSpec {
            name: crate::port::licence::LICENCE_VERB.into(),
            aliases: vec![crate::port::licence::LICENCE_VERB_ALIAS.into()],
            shape: ArgShape::Raw,
            switches: ["buy", "show"].iter().copied().map(SmolStr::new).collect(),
            help: crate::port::licence::LICENCE_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::licence::licence_cmd),
    )?;
    // ---- Doc 44 unit MW.23 (Q-44-40): `+enduser`, the Registry's Class III end-user
    // registration ----
    //
    // Under the module's `LegacyPostImage` class, `+licence`'s shape: the bare verb and
    // `/show` are pure reads; `/apply` previews and writes nothing; `/apply go` is ONE
    // command through the economy's own API (`register_end_user`: the fee to the launch's
    // Registry account and one entitlement unit to the actor, one transaction). No
    // authoritative submission. Registered unconditionally; without an Active launch it
    // says the Registry takes no registrations. Accepted from anywhere.
    // ---- Doc 47 CO.13: `+core/sell`, a stored core sold back to the fitting shop; and doc 47
    // CO.6: `+core`, `+core/buy` and `+core/fit`, the fitting shop's counter ----
    //
    // One verb. Registered unconditionally; a world whose hardware composes no buy-back, or no
    // Active launch, says so. `/sell <core>=go` submits one registered action, so the verb takes
    // the `Authoritative` class (`+survey`'s bracket). The counter's forms submit nothing from
    // the handler: the bare verb is a read, `/buy` and `/fit` preview, and with `go` keep one
    // request in the counter's RAM slot; its tick (`tacsim.core_counter`) submits each typed
    // action, as the shop's agent or as the player, and its provider checks it.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: crate::hardware::sale::SALE_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["buy", "fit", "sell", "offer", "offers", "accept"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: format!(
                "{}
{}
{}",
                crate::hardware::counter::CORE_HELP,
                crate::hardware::sale::SALE_HELP,
                crate::hardware::sale::resale::RESALE_HELP
            ),
            ..CommandSpec::default()
        },
        Arc::new(crate::hardware::counter::core_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: crate::launch::end_user::END_USER_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["apply", "show"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::launch::end_user::END_USER_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::launch::end_user::end_user_cmd),
    )?;
    // ---- Doc 18 cut IC13 (§4.1 "Losses, dormancy and release"; D-18-25; lead ruling
    // L9): `@coop/revoke`, staff ----
    //
    // The name doc 18 §4.1 and 18a §4 give (R8) outranks the common preference for a
    // switch on an existing verb. Under the module's `LegacyPostImage` class: the
    // recall's writes are the enrolment document, `end_lease`, `rehome_vault`, the
    // sailing plan, the hull's name and the placements — no authoritative submission.
    reg.command(
        CommandSpec {
            name: crate::port::recall::COOP_STAFF_VERB.into(),
            shape: ArgShape::EqPair,
            switches: ["revoke"].iter().copied().map(SmolStr::new).collect(),
            help: crate::port::recall::COOP_STAFF_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::recall::revoke_cmd),
    )?;
    // ---- Doc 18 cut IC9 (§4.2, §4.4; D-18-11, D-18-23, D-18-46): `+ship`, Authoritative ----
    //
    // Lead ruling L11 (the ceiling rule, mush-market's precedent): a CommandSpec is
    // one primary verb and takes the CEILING class of its switches, and
    // `+ship/undock` stages exactly one `tacsim_port_burn` submission. The class is
    // declared before the `reg.command` and the module default restored right
    // after. `+ship/plan` is a pure read; `+ship/undock` writes the hull's one
    // `tacsim:voyage:<hull>` document and submits the burn as the actor. Doc 18 cut
    // IC11: `/orders` is a read, `/order` writes the hull's one `tacsim:orders:<hull>`
    // document (and submits nothing; the port tick's order arm executes it). Doc 20
    // cut SM.2: `/lift` is `/undock`, the word for a pad.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: crate::port::ship::SHIP_VERB.into(),
            shape: ArgShape::Raw,
            switches: [
                "board", "leave", "hold", "plan", "undock", "lift", "orders", "order", "captives",
                "release", "mind", "posture",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: crate::port::ship::SHIP_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::port::ship::ship_cmd),
    )?;
    // ---- Doc 35 cut SF.R3 (§5, §6, D-35-9, D-35-10): `+helm` and `+tac`, Authoritative ----
    //
    // Gated on physical aboard presence (`hull_aboard_for_actor`) and `mush-sim` bridge
    // station assignments (`SpatialState.assignments` / `World::command_subjects_of`).
    // Writes validated `StandingOrder`s (`Heading`, `Thrust`, `Posture`) and records
    // deterministic `BubbleInputCommand`s onto the active `LocalSpaceBubble` input tape,
    // gating sensor/weapon targeting through `mush-propagation`'s `resolve_detection`.
    reg.command(
        CommandSpec {
            name: crate::space::HELM_VERB.into(),
            shape: ArgShape::Raw,
            switches: crate::space::HELM_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::space::HELM_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::space::helm_cmd),
    )?;
    reg.command(
        CommandSpec {
            name: crate::space::TAC_VERB.into(),
            shape: ArgShape::Raw,
            switches: crate::space::TAC_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::space::TAC_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::space::tac_cmd),
    )?;
    reg.command(
        CommandSpec {
            name: crate::space::MINE_VERB.into(),
            shape: ArgShape::Raw,
            switches: crate::space::MINE_SWITCHES
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: crate::space::MINE_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::space::mine_cmd),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    // ---- Doc 30 §8, §13 Q-30-5 (cut WG.7): `@ground`, live ground draft staging ----
    //
    // Staff-only verb that signs and hot-shelves a `GroundDraft` (`tacsim.<id>` +
    // `tacsim.pack.<id>`) into the running `TacsimStore` and `AtlasState.shelf`,
    // and optionally applies both packs immediately (`/stage/apply`). Supports
    // multi-chunk streaming (`/stage/begin`, `/stage/chunk`, `/stage/end[/apply]`)
    // so full 256×256 and 512×512 drafts from the Web Map Studio fit under the
    // gateway's 8 KiB line cap.
    reg.command(
        CommandSpec {
            name: "@ground".into(),
            shape: ArgShape::Raw,
            switches: ["stage", "apply", "begin", "chunk", "end", "check", "draft"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: GROUND_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(ground_cmd),
    )?;
    Ok(())
}

fn info(ctx: &mut Ctx<'_>, msg: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "tacsim", msg.into());
}

fn lines(ctx: &mut Ctx<'_>, rows: Vec<String>) {
    for row in rows {
        info(ctx, row);
    }
}

/// Staff, on `mush-market`'s exact test.
pub(crate) fn is_staff(w: &World, who: ObjId) -> bool {
    mush_core::perm::has_power(w, who, mush_core::Powers::SIM_ADMIN)
        || mush_core::perm::has_role(w, who, mush_core::Role::Royalty)
}

pub(crate) fn require_staff(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    if is_staff(ctx.w, ctx.actor) {
        Ok(())
    } else {
        Err(CmdError::msg("Permission denied."))
    }
}

fn store<'a>(ctx: &'a Ctx<'_>) -> Result<&'a TacsimStore, CmdError> {
    ctx.w
        .module_state::<TacsimStore>()
        .ok_or_else(|| CmdError::msg(NOT_ENABLED))
}

pub(crate) fn require_enabled(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    if store(ctx)?.enabled() {
        Ok(())
    } else {
        Err(CmdError::msg(NOT_ENABLED))
    }
}

/// Parse `<id>` or `<id>@<version>`.
fn parse_ref(text: &str) -> Option<(CanonicalId, Option<u32>)> {
    let text = text.trim();
    match text.rsplit_once('@') {
        Some((id, version)) => {
            let version: u32 = version.trim().parse().ok()?;
            (version > 0)
                .then(|| CanonicalId::parse_canonical(id.trim()).ok())
                .flatten()
                .map(|id| (id, Some(version)))
        }
        None => CanonicalId::parse_canonical(text).ok().map(|id| (id, None)),
    }
}

fn tacsim_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("seed") {
        seed_cmd(ctx)
    } else if ctx.switches.has("pin") {
        pin_cmd(ctx)
    } else if ctx.switches.has("time") {
        time_cmd(ctx)
    } else if ctx.switches.has("port") {
        port_cmd(ctx)
    } else if ctx.switches.has("tv") {
        tv_recovery_cmd(ctx)
    } else if ctx.switches.has("site") {
        // Doc 32 cut CF.1: the site record and its staff fixture; the staff gate precedes parsing.
        require_enabled(ctx)?;
        require_staff(ctx)?;
        crate::surface::site_record::command(ctx)
    } else {
        pack_cmd(ctx)
    }
}

/// Staff rig recovery uses an explicit object id; the staff gate precedes even parsing.
fn tv_recovery_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_enabled(ctx)?;
    require_staff(ctx)?;
    const USAGE: &str =
        "Usage: @tacsim/tv close|home|unload #<rig>, or @tacsim/tv home #<rig> #<hull>";
    let object = |word: Option<&str>| {
        word.and_then(|word| word.strip_prefix('#'))
            .and_then(crate::port::families::strict_decimal_u32)
            .map(ObjId)
    };
    let mut words = ctx.args.raw().split_whitespace();
    let operation = words.next().ok_or_else(|| CmdError::msg(USAGE))?;
    if !matches!(operation, "close" | "home" | "unload") {
        return Err(CmdError::msg(USAGE));
    }
    let tv = object(words.next()).ok_or_else(|| CmdError::msg(USAGE))?;
    // Doc 23 cut S.3 (A4): a home's optional third word, the hull to bring the rig into.
    let into = match words.next() {
        None => None,
        Some(word) if operation == "home" => {
            Some(object(Some(word)).ok_or_else(|| CmdError::msg(USAGE))?)
        }
        Some(_) => return Err(CmdError::msg(USAGE)),
    };
    if words.next().is_some() {
        return Err(CmdError::msg(USAGE));
    }
    let operation = operation.to_owned();
    crate::surface::recovery::command(ctx, &operation, tv, into)
}

// ---- E7r1: R5(a) — `@tacsim/time`, the rate policy's caller ---------------
//
// 10b §15.1 item 8, re-scoped: `Ctx::change_world_time_rate` existed with **zero
// callers** and `[tacsim.time]` was parsed and inert. This is the caller, and it is
// the whole of what was missing on this side — *journeys, tactical domains and
// propagation are already correct* (cut 6's `reanchor`, cut 8's
// `schedule_scan_clock_is_skippable`, cut 7's re-anchor + `clock_generation`
// Losses), so this pass pins them rather than rebuilding them.
//
// **`[tacsim.time]` still reaches `load_or_seed_world_timeline` never.** Generation
// one comes from `[game].ic_ratio`/`ic_epoch` and persisted truth wins thereafter;
// this verb opens a **later** generation on the kernel's own timeline, through the
// kernel's own call, and constructs no `GameClock` and no `WorldTimelineEpoch` of its
// own. §3.1's pinned `mush-server` test is untouched.

/// The four subsystems `[tacsim.time]` declares a catch-up policy for, in the order
/// they are announced. The words themselves are configuration, never constants here.
pub const CATCH_UP_SUBSYSTEMS: [&str; 4] = ["journeys", "production", "fronts", "domains"];

fn time_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_enabled(ctx)?;
    let lhs = ctx.args.lhs().trim().to_owned();
    let rhs = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(ToOwned::to_owned);
    match rhs {
        // `@tacsim/time rate=<n>` — rate generation write.
        Some(rhs) if lhs.eq_ignore_ascii_case("rate") => time_rate(ctx, &rhs),
        // `@tacsim/time freeze` / `@tacsim/time resume` — deliberate W-clock freeze/resume.
        None if lhs.eq_ignore_ascii_case("freeze") => time_freeze(ctx),
        None if lhs.eq_ignore_ascii_case("resume") => time_resume(ctx),
        // `@tacsim/time skip=<span> [go]`, `@tacsim/time skip=stop`.
        rhs if lhs.eq_ignore_ascii_case("skip") => crate::time_skip::command(ctx, rhs.as_deref()),
        _ => time_show(ctx),
    }
}

/// The declared policy words, paired with their subsystem, in announcement order.
fn declared_policies(ctx: &Ctx<'_>) -> Result<Vec<(&'static str, String)>, CmdError> {
    let time = store(ctx)?.config().time.clone();
    Ok(vec![
        ("journeys", time.catch_up_journeys),
        ("production", time.catch_up_production),
        ("fronts", time.catch_up_fronts),
        ("domains", time.catch_up_domains),
    ])
}

fn time_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.w.world_timeline().epochs().is_empty() {
        return Err(CmdError::msg("This world has no time generation."));
    }
    let epoch = ctx.w.world_timeline().current();
    let mut rows = vec![format!(
        "World time: generation {}, {} IC seconds per real second (anchored at IC {}).",
        epoch.generation, epoch.rate, epoch.ic_anchor
    )];
    if let Some(freeze) = ctx.w.world_timeline().freeze() {
        rows.push(format!(
            "  status: frozen at IC {} (since real {})",
            freeze.frozen_ic_unix, freeze.frozen_real_unix
        ));
    }
    rows.extend(crate::time_skip::show_row(ctx.w));
    for (subsystem, word) in declared_policies(ctx)? {
        rows.push(format!(
            "  {subsystem}: {}",
            if word.trim().is_empty() {
                "(no policy declared)".to_owned()
            } else {
                word
            }
        ));
    }
    lines(ctx, rows);
    Ok(())
}

fn time_freeze(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !is_staff(ctx.w, ctx.actor) {
        return Err(CmdError::msg(
            "Only staff freeze or resume the world's time.",
        ));
    }
    let freeze = ctx
        .freeze_world_time()
        .map_err(|error| CmdError::msg(format!("The world clock was not frozen: {error}")))?;
    lines(
        ctx,
        vec![format!(
            "World time frozen on generation {} at IC {} (real {}).",
            freeze.generation, freeze.frozen_ic_unix, freeze.frozen_real_unix
        )],
    );
    Ok(())
}

fn time_resume(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !is_staff(ctx.w, ctx.actor) {
        return Err(CmdError::msg(
            "Only staff freeze or resume the world's time.",
        ));
    }
    let (freeze, epoch) = ctx
        .resume_world_time()
        .map_err(|error| CmdError::msg(format!("The world clock was not resumed: {error}")))?;
    let unavailable_secs = epoch.real_anchor.saturating_sub(freeze.frozen_real_unix);
    lines(
        ctx,
        vec![format!(
            "World time resumed on generation {} at IC {} after {} real second(s) paused.",
            epoch.generation, epoch.ic_anchor, unavailable_secs
        )],
    );
    Ok(())
}

fn time_rate(ctx: &mut Ctx<'_>, rhs: &str) -> Result<(), CmdError> {
    if !is_staff(ctx.w, ctx.actor) {
        return Err(CmdError::msg("Only staff change the world's time rate."));
    }
    let rate: u32 = rhs
        .parse()
        .map_err(|_| CmdError::msg("Usage: @tacsim/time rate=<ic seconds per real second>"))?;
    // ---- C9/B10 (independent verify fold; owner decision F9(a)) ----
    //
    // The verb parsed a `u32` and validated only that it differed from the live rate,
    // and neither `Ctx::change_world_time_rate` nor `WorldTimeline::next_rate_epoch`
    // looked at the rate at all. `rate = 0` therefore stopped every `world_ic_now`
    // mechanism for ever — recovery cooldowns, production schedules, journey ETAs,
    // escalation cool-offs — while the compatibility `GameClock`'s two readers both
    // apply `.max(1)`, so the clock and calendar a player reads in the room kept
    // advancing at 1:1 against a stopped world. `u32::MAX` was accepted too.
    //
    // **Refused, naming the band, never clamped** — the pulse period's precedent next
    // door clamps, but a silently clamped *time rate* is a campaign act the staffer
    // did not make. The kernel refuses it as well
    // (`WorldTimelineError::RateOutOfBand`), so no other caller can install one
    // either; this arm exists to say so in a sentence a person can act on.
    if !(mush_core::MIN_WORLD_TIME_RATE..=mush_core::MAX_WORLD_TIME_RATE).contains(&rate) {
        return Err(CmdError::msg(format!(
            "The world time rate must be between {} and {} IC seconds per real second; {rate}              is outside that band and nothing was changed. A rate of 0 is not a pause: it              stops every world-IC mechanism while the clock a player reads keeps running.",
            mush_core::MIN_WORLD_TIME_RATE,
            mush_core::MAX_WORLD_TIME_RATE
        )));
    }
    let live = ctx.w.world_timeline().epochs().last().copied();
    // **One attributed act, and never a generation opened for nothing.** Re-typing
    // the live rate is refused rather than silently opening a second generation that
    // every subsystem would then have to react to.
    if live.is_some_and(|epoch| epoch.rate == rate) {
        return Err(CmdError::msg(format!(
            "The world already runs at {rate} IC seconds per real second."
        )));
    }
    // Read the policies BEFORE the change: `change_world_time_rate` is the last
    // fallible call this handler makes, and nothing after it may fail.
    let policies = declared_policies(ctx)?;
    let epoch = ctx
        .w
        .world_timeline()
        .epochs()
        .last()
        .copied()
        .ok_or_else(|| CmdError::msg("This world has no time generation."))?;
    let _ = epoch;
    let opened = ctx
        .change_world_time_rate(rate)
        .map_err(|error| CmdError::msg(format!("The rate was not changed: {error}")))?;
    // **Each subsystem's declared policy fires exactly once per generation**: one
    // announcement per subsystem, for the one generation this act opened.
    // Z1 (independent verify fold): the literal was wrapped without a `\`
    // continuation, so a player read ten spaces mid-sentence.
    let mut rows = vec![format!(
        "World time generation {} opens at {rate} IC seconds per real second. Nothing \
         already recorded is reinterpreted; every earlier generation stands.",
        opened.generation
    )];
    for (subsystem, word) in policies {
        rows.push(format!(
            "  {subsystem}: {}",
            if word.trim().is_empty() {
                "no policy declared — the subsystem's own default applies".to_owned()
            } else {
                word
            }
        ));
    }
    rows.push(
        "Journeys re-anchor and keep their remaining IC duration; a tactical domain \
         refuses a stale scan and pages per entry; propagation re-anchors and arms its \
         own losses; a work order started on the old generation pauses as \
         `TimelineChanged` at its next transition, and `@wo/restamp` re-anchors its \
         production schedule and its material reservations and resumes it."
            .to_owned(),
    );
    // F9(a): the epoch budget is a LIFETIME one — `MAX_WORLD_TIMELINE_EPOCHS` 4 096
    // generations, never reclaimed, because every old `ClockStamp` keeps its meaning
    // for ever. A staffer toggling the rate can exhaust it, so what is left is now
    // said out loud rather than discovered at 4 096.
    rows.push(format!(
        "  {} of {} world-time generations remain for the life of this world.",
        mush_core::MAX_WORLD_TIMELINE_EPOCHS.saturating_sub(ctx.w.world_timeline().epochs().len()),
        mush_core::MAX_WORLD_TIMELINE_EPOCHS
    ));
    lines(ctx, rows);
    Ok(())
}

// ---- Doc 18 cut IC3 — `@tacsim/port status`, the readiness report ----------

/// The one usage line of `@tacsim/port`.
pub const PORT_USAGE: &str = "Usage: @tacsim/port status | @tacsim/port clear #<hull> | \
     @tacsim/port seed <port> <design> <mark>=org:<organization> | \
     @tacsim/port haulers <port> [on|off] | @tacsim/port arm [on|off]";

/// `@tacsim/port [status]` (doc 18 §4.7; staff): the port readiness report
/// ([`crate::port::readiness()`]), a pure read of the port maps, the economy, org
/// and sim state and the live rate. Writes nothing.
///
/// `@tacsim/port clear #<hull>` (doc 18 cut IC9, lead ruling L29; staff): the
/// terminal for a held launch — an argument to the existing switch, no new
/// switch — through `crate::port::voyage::clear_cmd` (one `tacsim:voyage:<hull>`
/// whole-document write and a notice).
fn port_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_enabled(ctx)?;
    require_staff(ctx)?;
    let lhs = ctx.args.lhs().trim().to_owned();
    let mut words = lhs.split_whitespace();
    if words
        .next()
        .is_some_and(|word| word.eq_ignore_ascii_case("clear"))
    {
        let hull = match (words.next(), words.next()) {
            (Some(target), None) => target
                .strip_prefix('#')
                .and_then(crate::port::families::strict_decimal_u32)
                .map(ObjId),
            _ => None,
        };
        let Some(hull) = hull else {
            return Err(CmdError::msg(PORT_USAGE));
        };
        let reply = crate::port::voyage::clear_cmd(ctx, hull)?;
        info(ctx, reply);
        return Ok(());
    }
    if lhs
        .split_whitespace()
        .next()
        .is_some_and(|word| word.eq_ignore_ascii_case("seed"))
    {
        return port_seed(ctx, &lhs);
    }
    if lhs
        .split_whitespace()
        .next()
        .is_some_and(|word| word.eq_ignore_ascii_case("haulers"))
    {
        return port_haulers(ctx, &lhs);
    }
    if lhs
        .split_whitespace()
        .next()
        .is_some_and(|word| word.eq_ignore_ascii_case("arm"))
    {
        return port_arm(ctx, &lhs);
    }
    if !(lhs.is_empty() || lhs.eq_ignore_ascii_case("status")) {
        return Err(CmdError::msg(PORT_USAGE));
    }
    let rows = crate::port::readiness_in(ctx).render();
    lines(ctx, rows);
    Ok(())
}

/// `@tacsim/port haulers <port> [on|off]` (doc 48 unit EX.10; staff): a hauling house's rows, or
/// lay it up and open it again (`crate::port::hauler::haulers_cmd`).
fn port_haulers(ctx: &mut Ctx<'_>, lhs: &str) -> Result<(), CmdError> {
    let mut words = lhs.split_whitespace().skip(1);
    let (Some(port), set, None) = (words.next(), words.next(), words.next()) else {
        return Err(CmdError::msg(PORT_USAGE));
    };
    let set = match set.map(str::to_ascii_lowercase).as_deref() {
        None => None,
        Some("on") => Some(true),
        Some("off") => Some(false),
        Some(_) => return Err(CmdError::msg(PORT_USAGE)),
    };
    let entry = CanonicalId::new(port).map_err(|_| CmdError::msg(PORT_USAGE))?;
    let rows = crate::port::hauler::haulers_cmd(ctx, &entry, set).map_err(CmdError::msg)?;
    lines(ctx, rows);
    Ok(())
}

/// `@tacsim/port arm [on|off]` (doc 50 cut OP.4; staff): the Freeport arm's state, or lay it up
/// and open it again (`crate::stockpile::arm_cmd`).
fn port_arm(ctx: &mut Ctx<'_>, lhs: &str) -> Result<(), CmdError> {
    let mut words = lhs.split_whitespace().skip(1);
    let (set, None) = (words.next(), words.next()) else {
        return Err(CmdError::msg(PORT_USAGE));
    };
    let set = match set.map(str::to_ascii_lowercase).as_deref() {
        None => None,
        Some("on") => Some(true),
        Some("off") => Some(false),
        Some(_) => return Err(CmdError::msg(PORT_USAGE)),
    };
    let rows = crate::stockpile::arm_cmd(ctx, set);
    lines(ctx, rows);
    Ok(())
}

/// `@tacsim/port seed <port> <design> <mark>=org:<organization>` (doc 47 cut CO.9; staff): one
/// hull of `<design>` (a ship) commissioned for the organization at `<port>` under the fresh
/// `<mark>` (`crate::port::commission::seed`). The port's next fires lay her up, dock her and
/// title her to the organization on its root scope; `@asset/list owner=org:<organization>`
/// lists her once titled. A design is named with or without `tacsim.unit.`.
fn port_seed(ctx: &mut Ctx<'_>, lhs: &str) -> Result<(), CmdError> {
    let mut words = lhs.split_whitespace().skip(1);
    let (Some(port), Some(design), Some(mark), None) =
        (words.next(), words.next(), words.next(), words.next())
    else {
        return Err(CmdError::msg(PORT_USAGE));
    };
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_owned();
    if rhs.is_empty() {
        return Err(CmdError::msg(PORT_USAGE));
    }
    let owner = mush_economy::parse_principal(ctx, &rhs)
        .filter(|owner| matches!(owner, mush_org::PrincipalId::Organization(_)))
        .ok_or_else(|| CmdError::msg("No such organization."))?;
    let home = CanonicalId::new(port).map_err(|_| CmdError::msg(PORT_USAGE))?;
    let design = if design.starts_with(crate::port::commission::UNIT_PREFIX) {
        design.to_owned()
    } else {
        format!("{}{design}", crate::port::commission::UNIT_PREFIX)
    };
    let design = CanonicalId::new(design).map_err(|_| CmdError::msg(PORT_USAGE))?;
    let record =
        crate::port::commission::seed(ctx, &home, &design, mark, owner).map_err(CmdError::msg)?;
    info(
        ctx,
        format!(
            "Seeded order {}: {} {} for {rhs} at {home}; the port's next fires lay her up and \
             title her.",
            record.order, design, record.mark
        ),
    );
    Ok(())
}

// ---- E7r1: R2 — @corridor (ReadOnly) ---------------------------------------

/// The one existence-hiding refusal every `@corridor` switch answers with.
///
/// **Byte-identical for an unobserved corridor and one that was never authored**
/// (§4 rule 4): a route materialized from a seed pack this world has not applied,
/// a route id no pack declares, and a malformed argument all render this and
/// nothing else — so the verb is not a corridor-existence oracle.
pub const NO_SUCH_CORRIDOR: &str = "No such corridor.";

/// The behaviour a place carries when it is authored as a simulation domain's host.
///
/// `@corridor/domain` reads **this binding** and never `SpatialState::domain_of_host`
/// (independent verify fold, C5/B6; owner decision F8(b)): the binding is authored
/// data the pack and `@tacsim/seed` already publish, while the live domain record is
/// staff-only state that `mush_sim::commands::cmd_domain` guards with
/// `require_admin` on every one of its eleven switches.
pub const DOMAIN_HOST_BEHAVIOR: &str = "sim.domain";

fn corridor_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_enabled(ctx)?;
    if ctx.switches.has("rules") {
        corridor_rules(ctx)
    } else if ctx.switches.has("domain") {
        corridor_domain(ctx)
    } else {
        corridor_show(ctx)
    }
}

/// Resolve the argument to a materialized route, or the one refusal.
fn corridor_of(ctx: &Ctx<'_>, raw: &str) -> Result<mush_sim::RouteDef, CmdError> {
    let (id, version) = parse_ref(raw).ok_or_else(|| CmdError::msg(NO_SUCH_CORRIDOR))?;
    let store = store(ctx)?;
    let found = match version {
        // A version was named: it must be that pack's own route, not whichever pack
        // `resolve` would have chosen.
        Some(version) => store
            .routes()
            .find(|(_, v, def)| *v == version && def.id() == &id)
            .map(|(_, _, def)| def),
        None => store.route(&id),
    };
    // Doc 18 cut IC14 row 47: a named version falls back only to the latched
    // route of exactly that version, never to the newest-applied one.
    found
        .cloned()
        .or_else(|| match version {
            Some(version) => store.route_in_world_at(ctx.w, &id, version),
            None => store.route_in_world(ctx.w, &id),
        })
        .ok_or_else(|| CmdError::msg(NO_SUCH_CORRIDOR))
}

fn corridor_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let route = corridor_of(ctx, &raw)?;
    let (from, to) = route.endpoints();
    let controller = route
        .controller()
        .map_or_else(|| "unclaimed".to_owned(), |c| c.as_str().to_owned());
    let mut rows = vec![format!(
        "Corridor {}: #{} -> #{}, {} legs, drive class {}, propellant {}. Held by {controller}.",
        route.id(),
        from.0,
        to.0,
        route.legs().len(),
        route.drive_class(),
        route.propellant()
    )];
    // Doc 18 cut IC2 (§4.8, D-18-43): the pack's own sky through the one seam,
    // and the symbolic route behind the materialized one, so each leg can name its
    // two bodies and the distance between them at the epoch.
    let (sky, entry) = {
        let store = store(ctx)?;
        match store.route_source(ctx.w, &route) {
            Some((pack, entry)) => (
                Some(Sky::from_pack(pack, &store.config().time.ephemeris)),
                Some((pack.clone(), entry.clone())),
            ),
            None => (None, None),
        }
    };
    // S7 (T17): the sky's pin, when the corridor crosses between bodies — the
    // direct chord at the epoch (D-18-45), dated on the game calendar at the
    // origin body's own epoch, the instant the pin was taken at.
    if let (Some(km), Some((a, b))) = (route.distance_km(), route.bodies()) {
        let epoch = sky
            .as_ref()
            .and_then(|sky| sky.epoch_of(a))
            .unwrap_or(store(ctx)?.config().time.ephemeris.epoch);
        // Doc 19 cut A.1: the sky names its model (`kepler` for a lane whose
        // bodies carry element tables, `circular` for a fixture) and the chord
        // is the three-dimensional one.
        let model = sky.as_ref().map_or("unknown", Sky::model);
        rows.push(format!(
            "  direct chord at the epoch: {km} km ({} AU) between {a} and {b}; the {model} sky \
             at epoch {} (doc 19).",
            au_text(km),
            epoch_date(epoch)
        ));
    }
    // The body each symbolic place stands on, from the route's own pack.
    let body_of = |symbol: &CanonicalId| -> Option<CanonicalId> {
        let (pack, _) = entry.as_ref()?;
        match pack.entry(symbol) {
            Some(PackEntry::Location(place)) => place.body.clone(),
            _ => None,
        }
    };
    // Bounded by `mush_sim::MAX_LEGS`, which the wire re-checks on load, so the walk
    // is bounded on records the definition could possibly hold.
    let mut from_place: Option<CanonicalId> = entry.as_ref().map(|(_, e)| e.from.clone());
    for (index, leg) in route.legs().iter().enumerate() {
        let to_place: Option<CanonicalId> = entry
            .as_ref()
            .and_then(|(_, e)| e.legs.get(index))
            .map(|leg| leg.to.clone());
        let n = index.saturating_add(1);
        let (to, secs) = (leg.to().0, leg.base_s());
        // Doc 18 cut IC2: a leg between two bodies says how far apart they stand
        // at the origin body's epoch; any other leg reads as it always did.
        let between = match (
            sky.as_ref(),
            from_place.as_ref().and_then(&body_of),
            to_place.as_ref().and_then(&body_of),
        ) {
            (Some(sky), Some(a), Some(b)) if a != b => sky
                .epoch_of(&a)
                .and_then(|t| sky.distance_km(&a, t, &b, t))
                .map(|km| (a, b, km)),
            _ => None,
        };
        rows.push(match between {
            Some((a, b, km)) => format!(
                "  leg {n}: -> #{to} ({secs}s unladen); {a} to {b}, {} AU at the epoch.",
                au_text(km)
            ),
            None => format!("  leg {n}: -> #{to} ({secs}s unladen)"),
        });
        from_place = to_place;
    }
    lines(ctx, rows);
    Ok(())
}

/// Kilometres as astronomical units to three decimals, rounded half up in
/// integer arithmetic (doc 18 cut IC2's `@corridor/show` lines).
fn au_text(km: u64) -> String {
    let milli = (u128::from(km) * 1_000 + u128::from(AU_KM) / 2) / u128::from(AU_KM);
    format!("{}.{:03}", milli / 1_000, milli % 1_000)
}

fn corridor_rules(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let route = corridor_of(ctx, &raw)?;
    let mut rows = vec![format!(
        "Corridor {}: {}.",
        route.id(),
        if route.is_interdicted() {
            "interdicted"
        } else {
            "no leg is interdicted"
        }
    )];
    for (index, leg) in route.legs().iter().enumerate() {
        rows.push(format!(
            "  leg {}: hazard {}, interdiction {}{}",
            index.saturating_add(1),
            leg.hazard(),
            leg.interdiction(),
            if leg.is_interdicted() {
                " — crossing this boundary raises an interception"
            } else {
                ""
            }
        ));
    }
    lines(ctx, rows);
    Ok(())
}

fn corridor_domain(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let route = corridor_of(ctx, &raw)?;
    // ---- C5/B6 (independent verify fold; owner decision F8(b)) ----
    //
    // This used to read `SpatialState::domain_of_host(leg.to())` and print
    // *"leg N: #P presents into domain #D"* — the **live** domain's own id, to any
    // player, from a verb behind nothing but `require_enabled` and a `ReadOnly`
    // persistence class. `mush_sim::commands::cmd_domain` opens with `require_admin`
    // on all eleven of its switches, so the existence, id and status of a simulation
    // domain is staff-only everywhere else in the tree, and after R2 a live domain at
    // a corridor endpoint is exactly where an interception has just promoted. The
    // pass's own disclosure test composed no `mush-sim` module, so every leg answered
    // *"presents into no domain"* and the case was never exercised; the same test
    // pinned `!out.contains("domain #0")` as a proxy for "never a sentinel", but
    // `DomainId(0)` is a legitimate **first** domain.
    //
    // What the verb now renders is the **pack-derived** answer to the question its
    // own help text asks — *"the places an interception can actually promote"* —
    // built from the leg's authored `is_interdicted()` and the presence of a domain
    // **host binding** on the endpoint. No live `DomainId` crosses to any reader, and
    // the binding is the same authored fact `@tacsim/seed` and the pack already
    // publish.
    let host = mush_core::BehaviorId::new(DOMAIN_HOST_BEHAVIOR);
    let mut rows = Vec::new();
    for (index, leg) in route.legs().iter().enumerate() {
        let bound = host
            .as_ref()
            .is_ok_and(|id| ctx.w.has_behavior(leg.to(), id));
        let n = index.saturating_add(1);
        let place = leg.to().0;
        rows.push(match (bound, leg.is_interdicted()) {
            (true, true) => {
                format!("  leg {n}: #{place} is a domain host; an interception here can promote")
            }
            (true, false) => format!(
                "  leg {n}: #{place} is a domain host, but this leg is not interdicted; nothing \
                 promotes here"
            ),
            (false, _) => {
                format!("  leg {n}: #{place} hosts no domain; an interception here raises nothing")
            }
        });
    }
    rows.insert(
        0,
        format!("Corridor {}: {} legs.", route.id(), route.legs().len()),
    );
    lines(ctx, rows);
    Ok(())
}

// ---- @tacsim/pack ----------------------------------------------------------

fn pack_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_enabled(ctx)?;
    let arg = ctx.args.raw().trim().to_string();
    let mut words = arg.split_whitespace();
    match words.next().unwrap_or("list") {
        "list" => pack_list(ctx),
        "show" => {
            let named = words.next().unwrap_or_default().to_string();
            let cursor = words.next().unwrap_or_default().to_string();
            pack_show(ctx, &named, &cursor)
        }
        "verify" => {
            let named = words.next().unwrap_or_default().to_string();
            pack_verify(ctx, &named)
        }
        _ => Err(CmdError::msg(
            "@tacsim/pack list | show <id>[@<version>] [<from-entry>] | verify [<id>[@<version>]]",
        )),
    }
}

/// Whether this viewer may see this pack at all.
///
/// A rules pack is the rules and is public; a campaign-seed pack names what a world
/// was built out of and is staff's. Nothing else discriminates.
fn may_view(kind: PackKind, staff: bool) -> bool {
    matches!(kind, PackKind::RulesDefinition) || staff
}

fn pack_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let staff = is_staff(ctx.w, ctx.actor);
    let store = store(ctx)?;
    let mut rows: Vec<String> = Vec::new();
    // Two different budgets, on purpose (B2). The WORK is bounded on records VISITED,
    // not matched: the loop stops after PACK_PAGE candidates whether or not this viewer
    // may see them (D-LBK-5). The MARKER is bounded on records this viewer may SEE, so
    // it never reports the existence of packs the viewer may not know about — a window
    // full of hidden packs is byte-identical to an empty server.
    let mut viewable = 0_usize;
    for (visited, loaded) in store.packs().enumerate() {
        if visited >= PACK_PAGE {
            break;
        }
        let manifest = loaded.pack.manifest();
        if !may_view(manifest.kind(), staff) {
            continue;
        }
        viewable += 1;
        rows.push(format!(
            "{}@{} [{}] {} entries, digest {}",
            manifest.id(),
            manifest.version(),
            crate::pack::kind_word(manifest.kind()),
            loaded.pack.entries().len(),
            &manifest.digest().to_hex()[..12]
        ));
    }
    // The marker fires on a full page of VIEWABLE rows and on nothing else, so it
    // reports only what this viewer has already been shown.
    if viewable >= PACK_PAGE {
        rows.push(format!(
            "(more than {PACK_PAGE} packs are loaded; name one with @tacsim/pack show)"
        ));
    }
    if rows.is_empty() {
        rows.push("No packs are loaded.".to_string());
    }
    lines(ctx, rows);
    Ok(())
}

/// One pack, and **one page** of its entries (independent verify B3).
///
/// The entry loop used to be unpaged, so `@tacsim/pack show <public rules pack>` from
/// any player emitted three header rows plus one message per entry — 515 output events
/// at [`crate::MAX_PACK_ENTRIES`], on a tree where every other listing surface pages and
/// `mush-core`'s `Outbox` has no per-command message cap to fall back on. `cursor` is an
/// **argument**, not a switch: it names the entry id to resume from, which the trailing
/// row prints for you.
fn pack_show(ctx: &mut Ctx<'_>, arg: &str, cursor: &str) -> Result<(), CmdError> {
    let staff = is_staff(ctx.w, ctx.actor);
    let Some((id, version)) = parse_ref(arg) else {
        return Err(CmdError::msg(NO_SUCH_PACK));
    };
    let cursor = cursor.trim();
    let cursor = if cursor.is_empty() {
        None
    } else {
        match CanonicalId::parse_canonical(cursor) {
            Ok(cursor) => Some(cursor),
            // An unreadable cursor is an unreadable reference, and answers the way
            // every other unreadable reference here does.
            Err(_) => return Err(CmdError::msg(NO_SUCH_PACK)),
        }
    };
    let store = store(ctx)?;
    let version = match version.or_else(|| store.newest_loaded(&id)) {
        Some(version) => version,
        None => return Err(CmdError::msg(NO_SUCH_PACK)),
    };
    let Some(loaded) = store.pack(&id, version) else {
        return Err(CmdError::msg(NO_SUCH_PACK));
    };
    let manifest = loaded.pack.manifest();
    if !may_view(manifest.kind(), staff) {
        // Byte-identical to an id that was never published.
        return Err(CmdError::msg(NO_SUCH_PACK));
    }
    let mut rows = vec![
        format!(
            "{}@{} [{}]",
            manifest.id(),
            manifest.version(),
            crate::pack::kind_word(manifest.kind())
        ),
        format!("digest {}", manifest.digest().to_hex()),
    ];
    if manifest.requires().is_empty() {
        rows.push("requires nothing".to_string());
    } else {
        rows.push(format!(
            "requires {}",
            manifest
                .requires()
                .iter()
                .map(|r| format!("{}@{}", r.id, r.version))
                .collect::<Vec<_>>()
                .join(", ")
        ));
    }
    let mut rendered = 0_usize;
    let mut remaining = 0_usize;
    let mut resume: Option<&CanonicalId> = None;
    for (entry_id, entry) in loaded.pack.entries() {
        if cursor.as_ref().is_some_and(|from| entry_id < from) {
            continue;
        }
        if rendered >= PACK_PAGE {
            remaining += 1;
            if resume.is_none() {
                resume = Some(entry_id);
            }
            continue;
        }
        rendered += 1;
        let detail = match entry {
            PackEntry::Commodity(def) => {
                let used = if def.in_use { " (in use)" } else { "" };
                format!("{}{used}", def.label)
            }
            PackEntry::Recipe(def) => format!(
                "{} — {} in, {} out",
                def.label,
                def.inputs.len(),
                def.outputs.len()
            ),
            PackEntry::HardwareRecipe(def) => {
                use mush_economy::core_integration::CoreClass;
                format!(
                    "{} — Class I/II/III: {}/{}/{} hourly work units",
                    def.label(),
                    def.work_units(CoreClass::I),
                    def.work_units(CoreClass::II),
                    def.work_units(CoreClass::III)
                )
            }
            PackEntry::HardwareCatalogue(def) => {
                use mush_economy::core_integration::CoreClass;
                format!(
                    "governed cores I/II/III: {}/{}/{} cr; fitting {} cr; Basin monthly dies {}/{}/{}",
                    def.finished_minor(CoreClass::I) / 100,
                    def.finished_minor(CoreClass::II) / 100,
                    def.finished_minor(CoreClass::III) / 100,
                    def.fitting_minor() / 100,
                    def.monthly_dies()[0],
                    def.monthly_dies()[1],
                    def.monthly_dies()[2]
                )
            }
            PackEntry::Location(def) => format!("{} [{}]", def.label, def.role),
            // E7 cut 3: the authored **bands** and never the authored reserve.
            // `@tacsim/pack show` is a staff-adjacent catalogue read, but the
            // reserve is exactly the number cut 3's whole fog budget was spent
            // closing, and a pack listing must not be the way around it.
            PackEntry::Deposit(def) => format!(
                "{} at {} — {} (grade band {}, reserve band {})",
                def.label, def.place, def.commodity, def.grade_class, def.reserve_class
            ),
            PackEntry::Route(route) => format!(
                "{} → {}, {} legs, drive {}",
                route.from,
                route.to,
                route.legs.len(),
                route.drive_class
            ),
            // E7 cut 4: the authored capability set and slot cap — catalogue
            // policy, disclosing nothing a viewer may not know.
            PackEntry::Facility(def) => format!(
                "{} at {} — {} slots, {} capabilities",
                def.label,
                def.at,
                def.slots,
                def.capabilities.len()
            ),
            // E7 cut 9: the authored constraint set. `exact` is a DERIVED
            // predicate (`minimum == maximum`), rendered as such rather than
            // stored as a mode.
            PackEntry::Formation(def) => format!(
                "{} — {} echelon {}, {}",
                def.label,
                def.branch,
                def.echelon,
                if def.minimum == def.maximum {
                    format!("exactly {}", def.minimum)
                } else {
                    format!(
                        "{}-{} (prefers {})",
                        def.minimum, def.maximum, def.preferred
                    )
                }
            ),
            // S7 (T17): the sky, as authored — an orbit, a period, a phase.
            PackEntry::Body(def) => format!(
                "body — {:.3} AU, {:.2} days, {:.1}° at the epoch{}",
                def.orbit_uau as f64 / 1_000_000.0,
                def.period_mdays as f64 / 1_000.0,
                def.phase_mdeg as f64 / 1_000.0,
                // Doc 19 cut A.1: a body on an element table says so.
                if def.is_keplerian() {
                    format!("; kepler, {} element rows", def.elements.len())
                } else {
                    String::new()
                }
            ),
            // 16b cut C.2: doc 16 §4's six. Each renders the shape a reviewer
            // checks a version bump against, and nothing a listing should not
            // carry — these are rules definitions, so there is no fog to keep.
            // 16b cut X.2: the speed shown is the unit's first declared mode's —
            // its tracks if it has any, its legs otherwise — which is the mode
            // `tracked_rules` and the arena both take.
            PackEntry::Unit(def) => format!(
                "{} — {} sections, {} components, {} cm/s",
                def.label,
                def.sections.len(),
                def.components.len(),
                crate::definitions::tracked_rules(def).max_speed_cms
            ),
            PackEntry::Weapon(def) => format!(
                "{} — {}, {} cm at {} ms, {}",
                def.label,
                def.delivery.as_str(),
                def.max_range_cm(),
                def.cycle_ms,
                def.ammunition
            ),
            PackEntry::Ammunition(def) => format!(
                "{} — {} damage, {} per load",
                def.label, def.damage, def.count_per_load
            ),
            PackEntry::Sensor(def) => format!(
                "{} — {} cells, classifies after {} ms",
                def.label, def.max_range_cells, def.classify_after_ms
            ),
            // 17b cut M3.1: a core is its class and its governed bit; the
            // figures are the class table's.
            PackEntry::Core(def) => format!(
                "{} — class {}, {}",
                def.label,
                def.class.as_str(),
                if def.governed {
                    "governed"
                } else {
                    "ungoverned"
                }
            ),
            // Doc 39 cut IN.1: a plant is its mass and its states.
            PackEntry::Plant(def) => format!(
                "{} — {} kg, {} states",
                def.label,
                def.mass_kg,
                def.states.len()
            ),
            PackEntry::Resolution(def) => format!(
                "{} — {} curve points, clamped {}‰ to {}‰",
                def.label,
                def.hit_curve.len(),
                def.p_min,
                def.p_max
            ),
            PackEntry::Arena(def) => format!(
                "{} — {}×{} at {} cm, {} units, {} waypoints",
                def.label,
                def.cols,
                def.rows,
                def.cell_cm,
                def.tanks.len(),
                def.waypoints.nodes.len()
            ),
            // Doc 18 cut IC3: a port is its venue, its place and its institutions.
            PackEntry::Port(def) => format!(
                "port {} at {}, {} orgs",
                def.venue,
                def.location,
                def.orgs.len()
            ),
            // Doc 49 unit CC.6: a space mount row is its family; a fit is its unit and mounts.
            PackEntry::SpaceMount(def) => format!("{} — {}", def.label, def.family.as_str()),
            PackEntry::SpaceFit(def) => format!(
                "{} — fits {}, {} mounts",
                def.label,
                def.unit,
                def.mounts.len()
            ),
            // Doc 50 cut KC.0: the regions block is its rows.
            PackEntry::Regions(def) => format!("{} regions", def.rows.len()),
        };
        rows.push(format!("  {entry_id} ({}) {detail}", entry.label()));
    }
    if let Some(resume) = resume {
        rows.push(format!(
            "({remaining} more entries; @tacsim/pack show {}@{} {resume})",
            manifest.id(),
            manifest.version()
        ));
    }
    lines(ctx, rows);
    Ok(())
}

/// Re-hash the loaded packs and compare them with **the ledger**.
///
/// Two independent findings meet here. **B1:** this loop was gated by `require_enabled`
/// alone and had no page bound at all, so one invocation from any player canonically
/// re-encoded and SHA-256'd every loaded pack — up to `MAX_CONFIGURED_PACKS` ×
/// `MAX_PACK_BYTES` = 32 MiB — synchronously on the world's single writer task, at
/// command rate, emitting one message per pack. It is now **staff-only** (the owner's
/// decision of 2026-09-05) and paged on records **visited**, exactly as `pack_list` is.
/// **P1:** it compared `loaded.pack.computed_digest()` with `manifest.digest()`, which
/// is the equality `load_pack` already proved at boot over the same in-memory value
/// that nothing mutates — a tautology that could only ever print `ok`, paying 32 MiB to
/// prove nothing. The comparison that can actually say something is against the
/// **`tacsim:pack:` ledger row**: the digest this world published that version under.
/// `boot_reconcile` refuses a boot where those disagree, so a `MISMATCH` here is the
/// same fact seen from the other side rather than a second policy.
fn pack_verify(ctx: &mut Ctx<'_>, arg: &str) -> Result<(), CmdError> {
    require_staff(ctx)?;
    let staff = is_staff(ctx.w, ctx.actor);
    let wanted = (!arg.trim().is_empty()).then(|| parse_ref(arg)).flatten();
    if !arg.trim().is_empty() && wanted.is_none() {
        return Err(CmdError::msg(NO_SUCH_PACK));
    }
    let store = store(ctx)?;
    let mut rows: Vec<String> = Vec::new();
    let mut more = false;
    // Re-hash the LOADED bytes and compare them with the digest this world PUBLISHED
    // that version under. It re-reads no file: a file whose declared digest did not
    // match its content was refused at boot, naming the file. Without a ledger row
    // there is nothing but the declaration to compare with, and the answer says so
    // rather than pretending to more.
    let verdict = |loaded: &crate::LoadedPack| -> String {
        let manifest = loaded.pack.manifest();
        let published = store.published_digest(manifest.id(), manifest.version());
        let outcome = match loaded.pack.computed_digest() {
            Ok(computed) => match published {
                Some(row) if row == computed => "ok".to_string(),
                Some(row) => format!(
                    "MISMATCH (published as {}, content hashes to {})",
                    row.to_hex(),
                    computed.to_hex()
                ),
                None if computed == manifest.digest() => "ok (not in the ledger)".to_string(),
                None => format!(
                    "MISMATCH (declared {}, content hashes to {})",
                    manifest.digest().to_hex(),
                    computed.to_hex()
                ),
            },
            Err(error) => format!("UNVERIFIABLE ({error})"),
        };
        format!("{}@{} {outcome}", manifest.id(), manifest.version())
    };
    // A named pack is a **lookup**, not a scan: it is exactly one re-hash, and it stays
    // reachable however many packs a server loads.
    if let Some((id, wanted_version)) = wanted {
        let Some(version) = wanted_version.or_else(|| store.newest_loaded(&id)) else {
            return Err(CmdError::msg(NO_SUCH_PACK));
        };
        let Some(loaded) = store.pack(&id, version) else {
            return Err(CmdError::msg(NO_SUCH_PACK));
        };
        if !may_view(loaded.pack.manifest().kind(), staff) {
            return Err(CmdError::msg(NO_SUCH_PACK));
        }
        let row = verdict(loaded);
        lines(ctx, vec![row]);
        return Ok(());
    }
    let mut matched = false;
    for (visited, loaded) in store.packs().enumerate() {
        if visited >= PACK_PAGE {
            more = true;
            break;
        }
        if !may_view(loaded.pack.manifest().kind(), staff) {
            continue;
        }
        matched = true;
        rows.push(verdict(loaded));
    }
    if !matched {
        return Err(CmdError::msg(NO_SUCH_PACK));
    }
    if more {
        rows.push(format!(
            "(more than {PACK_PAGE} packs are loaded; name one with @tacsim/pack verify <id>)"
        ));
    }
    lines(ctx, rows);
    Ok(())
}

// ---- @tacsim/seed ----------------------------------------------------------

fn refuse_seed(error: &SeedError) -> CmdError {
    match error {
        SeedError::NoSuchPack => CmdError::msg(NO_SUCH_PACK),
        other => CmdError::msg(other.to_string()),
    }
}

fn seed_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_staff(ctx)?;
    require_enabled(ctx)?;
    let arg = ctx.args.raw().trim().to_string();
    let mut words = arg.split_whitespace();
    let named = words.next().unwrap_or_default().to_string();
    let mode = words.next().unwrap_or("dry").to_lowercase();
    let default_corridor = store(ctx)?.config().corridor.clone();
    let target = if named.is_empty() {
        default_corridor
    } else {
        named
    };
    // S9.1: `<pack>[@<version>]` — a named version, else the newest loaded.
    let (name, wanted) = match target.trim().rsplit_once('@') {
        Some((name, version)) => match version.parse::<u32>() {
            Ok(v) => (name.to_string(), Some(v)),
            Err(_) => return Err(CmdError::msg(NO_SUCH_PACK)),
        },
        None => (target.trim().to_string(), None),
    };
    let Ok(pack) = CanonicalId::parse_canonical(&name) else {
        return Err(CmdError::msg(NO_SUCH_PACK));
    };
    let plan = match seed::plan(store(ctx)?, ctx.w, &pack, wanted) {
        Ok(plan) => plan,
        // **The HIT.** This exact `(pack, version)` is already applied, so the honest
        // answer is "done, and nothing was written" — not a refusal. A *different*
        // version is a refusal naming the applied one, and falls through below.
        Err(SeedError::AlreadyApplied { pack, version }) => {
            info(
                ctx,
                format!(
                    "{pack}@{version} has already been applied to this world; nothing was written."
                ),
            );
            return Ok(());
        }
        Err(other) => return Err(refuse_seed(&other)),
    };
    match mode.as_str() {
        "dry" => {
            let mut rows = vec![match plan.update_from {
                Some(from) => format!(
                    "{}@{} would update the corridor applied at @{from}: {} place(s), rooms kept. Nothing has been written.",
                    plan.pack,
                    plan.version,
                    plan.objects.len()
                ),
                None => format!(
                    "{}@{} would create {} object(s). Nothing has been written.",
                    plan.pack,
                    plan.version,
                    plan.objects.len()
                ),
            }];
            for object in &plan.objects {
                rows.push(format!(
                    "  {} — {} [{}]",
                    object.id, object.label, object.role
                ));
            }
            lines(ctx, rows);
            Ok(())
        }
        "commit" => {
            let owner = ctx.actor;
            let outcome = seed::apply(ctx, &plan, owner).map_err(|e| refuse_seed(&e))?;
            // The module's one irreversible command, so its confirmation waits on the
            // durable ack the way every other irreversible staff command on this tree
            // does (independent verify S7; `Ctx::gate_on_durable_ack`). Not strict: the
            // objects and the latch are lost together (the one-batch argument), so
            // re-running after a dropped write is correct and the staffer is better off
            // being told which command may not have survived.
            ctx.gate_on_durable_ack();
            let line = if outcome.through_content {
                format!(
                    "{}@{} applied through the content latch: {} created, {} updated, {} retired{}. \
                     A second commit is a HIT.",
                    outcome.pack,
                    outcome.version,
                    outcome.created,
                    outcome.updated,
                    outcome.retired,
                    outcome
                        .anomaly
                        .as_ref()
                        .map(|a| format!(" (stopped part way: {a})"))
                        .unwrap_or_default()
                )
            } else {
                format!(
                    "{}@{} applied: {} object(s) created, and the latch was written in the same \
                     batch. A second commit is a HIT.",
                    outcome.pack, outcome.version, outcome.created
                )
            };
            info(ctx, line);
            Ok(())
        }
        _ => Err(CmdError::msg(
            "@tacsim/seed <pack>[@<version>] [dry|commit]",
        )),
    }
}

// ---- @tacsim/pin -----------------------------------------------------------

/// The usage line every malformed `@tacsim/pin` answers with.
const PIN_USAGE: &str = "@tacsim/pin <subject>=<pack>@<version> | <subject>= | list";

fn pin_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_staff(ctx)?;
    require_enabled(ctx)?;
    let subject = ctx.args.lhs().trim().to_string();
    let target = ctx.args.rhs().map(|rhs| rhs.trim().to_string());
    // `@tacsim/pin list` — the family was uncapped, undeletable and invisible from the
    // game until B4 (`grep ModuleWrite::Del` over the crate found none), so it now has
    // a way to be read and a way to be drained, both paged like every other listing.
    if target.is_none() && subject.eq_ignore_ascii_case("list") {
        return pin_list(ctx);
    }
    let Some(target) = target else {
        return Err(CmdError::msg(PIN_USAGE));
    };
    if subject.is_empty() {
        return Err(CmdError::msg(PIN_USAGE));
    }
    let Ok(subject) = CanonicalId::parse_canonical(&subject) else {
        return Err(CmdError::msg(PIN_USAGE));
    };
    // `@tacsim/pin <subject>=` — the unpin path, the crate's one `ModuleWrite::Del`.
    if target.is_empty() {
        return pin_clear(ctx, &subject);
    }
    let Some((pack, Some(version))) = parse_ref(&target) else {
        return Err(CmdError::msg(
            "A pin names one exact version: @tacsim/pin <subject>=<pack>@<version>",
        ));
    };
    // A pin to a version this server does not load would be a pin to nothing, which
    // is worse than no pin: resolution would refuse for ever with no way to tell
    // whether the operator meant it. Refuse at the command instead.
    //
    // And the pinned pack must **declare the subject** (B4/P4). `resolve` gives a pin
    // absolute precedence, ahead of the `candidates` scan that would otherwise have
    // answered `Unknown`, so a typo'd or stale subject name became a durable pin
    // answering `Ok` for a definition no pack declares — contradicting the store's own
    // "a pin wins and is exact" and handing cut 2 onward a resolvable id with nothing
    // behind it. The refusal reuses the existing existence-hiding message, so no new
    // oracle appears.
    let store = store(ctx)?;
    let Some(loaded) = store.pack(&pack, version) else {
        return Err(CmdError::msg(NO_SUCH_PACK));
    };
    if loaded.pack.entry(&subject).is_none() {
        return Err(CmdError::msg(NO_SUCH_PACK));
    }
    // Bounded like every other document family in the programme (10b §7). Re-pinning a
    // subject that already has a pin replaces it and is never past the cap.
    if store.pin(&subject).is_none() && store.pins().count() >= MAX_PINS {
        return Err(CmdError::msg(format!(
            "This world already carries {MAX_PINS} pins, which is the maximum; remove one with \
             @tacsim/pin <subject>= first."
        )));
    }
    let pinned_at = ctx.world_ic_now();
    let record = match PinRecord::new(subject.clone(), pack.clone(), version, pinned_at) {
        Ok(record) => record,
        Err(error) => return Err(CmdError::msg(error.to_string())),
    };
    put_pin(ctx, record);
    persist_meta(ctx);
    info(
        ctx,
        format!(
            "{subject} is pinned to {pack}@{version}; publishing a newer version will not move it."
        ),
    );
    Ok(())
}

/// Every pin this world carries, paged on records **visited**.
fn pin_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let store = store(ctx)?;
    let mut rows: Vec<String> = Vec::new();
    let mut more = false;
    for (visited, pin) in store.pins().enumerate() {
        if visited >= PACK_PAGE {
            more = true;
            break;
        }
        rows.push(format!(
            "{} -> {}@{}",
            pin.subject(),
            pin.pack(),
            pin.version()
        ));
    }
    if rows.is_empty() {
        rows.push("No subjects are pinned.".to_string());
    } else if more {
        rows.push(format!(
            "(more than {PACK_PAGE} subjects are pinned; the cap is {MAX_PINS})"
        ));
    }
    lines(ctx, rows);
    Ok(())
}

/// Remove one subject's pin.
///
/// Answering "there was no such pin" out loud is right here and is not an oracle: this
/// switch is staff-only, and a pin is this world's own bookkeeping rather than a fact
/// about a pack.
fn pin_clear(ctx: &mut Ctx<'_>, subject: &CanonicalId) -> Result<(), CmdError> {
    if store(ctx)?.pin(subject).is_none() {
        return Err(CmdError::msg(format!("{subject} is not pinned.")));
    }
    del_pin(ctx, subject);
    persist_meta(ctx);
    info(
        ctx,
        format!("{subject} is no longer pinned; it resolves by the ordinary rule again."),
    );
    Ok(())
}

// ---------------------------------------------------------------------------
// @ground — Doc 30 §8, §13 Q-30-5 (cut WG.7): live ground draft staging
// ---------------------------------------------------------------------------

const GROUND_HELP: &str = "\
@ground/stage[/apply] <draft_json | id | preset[:seed][:id]>
@ground/stage/begin .. @ground/stage/chunk <slice> .. @ground/stage/end[/apply]
@ground/check <draft_json | id | preset[:seed][:id]>
@ground/draft <id>

Staff-only live ground draft staging (doc 30 §8, Q-30-5). Signs and hot-shelves
a GroundDraft (`tacsim.<id>` + `tacsim.pack.<id>`) into the running TacSim store
and Atlas shelf without a server restart; `/apply` applies both packs immediately
when the simulator center is idle.";

fn resolve_ground_draft(w: &World, raw: &str) -> Result<crate::ground::GroundDraft, CmdError> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return Err(CmdError::msg(
            "Usage: @ground/stage[/apply] <draft_json | id | preset[:seed][:id]>",
        ));
    }
    if trimmed.starts_with('{') {
        return crate::ground::GroundDraft::from_json(trimmed)
            .map_err(|e| CmdError::msg(format!("Invalid ground draft JSON: {e}")));
    }
    if let Ok(draft) = crate::ground::draft_from_world(w, trimmed) {
        return Ok(draft);
    }
    // Parse `<preset>[:<seed>][:<id>]` (e.g. `mars_canyon` or `mars_canyon:42:red_gulch`).
    let mut parts = trimmed.split(':');
    let preset = parts.next().unwrap_or(trimmed);
    let seed = match parts.next() {
        Some(s) if !s.is_empty() => s
            .parse::<u64>()
            .map_err(|_| CmdError::msg(format!("Invalid seed `{s}` in `{trimmed}`.")))?,
        _ => 2350,
    };
    let custom_id = parts.next().filter(|s| !s.is_empty());
    let mut draft =
        crate::ground::generate(preset, seed, None).map_err(|e| CmdError::msg(e.to_string()))?;
    if let Some(id) = custom_id {
        draft.id = id.to_owned();
    }
    Ok(draft)
}

fn report_staged(ctx: &mut Ctx<'_>, staged: &crate::ground::StagedGround) {
    let short_atlas: String = staged.atlas_digest.chars().take(12).collect();
    let short_arena: String = staged.arena_digest.chars().take(12).collect();
    if staged.applied {
        info(
            ctx,
            format!(
                "Staged and applied ground `{}`: {}@{} (digest {}…) and {}@{} (digest {}…). \
                 Arena tacsim.arena.{} is live.",
                staged.id,
                staged.atlas_pack_id,
                staged.atlas_version,
                short_atlas,
                staged.arena_pack_id,
                staged.arena_version,
                short_arena,
                staged.id,
            ),
        );
    } else {
        let atlas_fp = staged.atlas_plan_fingerprint.as_deref().unwrap_or("");
        let arena_fp = staged.arena_plan_fingerprint.as_deref().unwrap_or("");
        info(
            ctx,
            format!(
                "Staged ground `{}` on shelf: {}@{} (digest {}…, fingerprint {}) and {}@{} \
                 (digest {}…, fingerprint {}). Next: `@atlas/pack plan {}` / `@atlas/pack apply \
                 {} {}` then `@atlas/pack plan {}` / `@atlas/pack apply {} {}` (or \
                 `@ground/stage/apply`).",
                staged.id,
                staged.atlas_pack_id,
                staged.atlas_version,
                short_atlas,
                atlas_fp,
                staged.arena_pack_id,
                staged.arena_version,
                short_arena,
                arena_fp,
                staged.atlas_pack_id,
                staged.atlas_pack_id,
                atlas_fp,
                staged.arena_pack_id,
                staged.arena_pack_id,
                arena_fp,
            ),
        );
    }
}

fn ground_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_staff(ctx)?;
    require_enabled(ctx)?;

    let has_stage = ctx.switches.has("stage");
    let has_apply = ctx.switches.has("apply");
    let has_begin = ctx.switches.has("begin");
    let has_chunk = ctx.switches.has("chunk");
    let has_end = ctx.switches.has("end");
    let has_check = ctx.switches.has("check");
    let has_draft = ctx.switches.has("draft");

    if has_draft {
        let id = ctx.args.raw().trim().to_owned();
        if id.is_empty() {
            return Err(CmdError::msg("Usage: @ground/draft <arena_id>"));
        }
        let draft = crate::ground::draft_from_world(ctx.w, &id)
            .map_err(|e| CmdError::msg(e.to_string()))?;
        let json = draft
            .to_json_pretty()
            .map_err(|e| CmdError::msg(e.to_string()))?;
        info(
            ctx,
            format!(
                "GroundDraft `{}` ({}×{}, biome `{}`, v{}/v{}, {} bytes):\n{}",
                draft.id,
                draft.cols,
                draft.rows,
                draft.biome,
                draft.atlas_version,
                draft.arena_version,
                json.len(),
                json,
            ),
        );
        return Ok(());
    }

    if has_check {
        let raw = ctx.args.raw().to_owned();
        let draft = resolve_ground_draft(ctx.w, &raw)?;
        let report = crate::ground::check(&draft).map_err(|e| CmdError::msg(e.to_string()))?;
        let status = if report.passed { "PASS" } else { "FAIL" };
        let mut msg = format!(
            "[{status}] ground `{}` ({}×{}, {} quadrants, map {}/{} B): tracked {}%, \
             wheeled {}%, legged {}%, max grade {}%, max road grade {}%, entry step {} cm.",
            report.id,
            report.cols,
            report.rows,
            report.quadrants,
            report.map_bytes,
            report.map_max_bytes,
            report.tracked_passable_pct,
            report.wheeled_passable_pct,
            report.legged_passable_pct,
            report.max_grade_pct,
            report.max_road_grade_pct,
            report.max_entry_zone_step_cm,
        );
        if !report.failures.is_empty() {
            msg.push_str(" Failures: ");
            msg.push_str(&report.failures.join("; "));
        }
        info(ctx, msg);
        return Ok(());
    }

    if has_begin {
        let actor = ctx.actor;
        let store = ctx
            .w
            .module_state_mut::<TacsimStore>()
            .ok_or_else(|| CmdError::msg(NOT_ENABLED))?;
        store.ground_stage_buffers.insert(actor, String::new());
        info(
            ctx,
            format!(
                "Ground stage buffer opened (max {} bytes). Send @ground/stage/chunk <slice> \
                 and finish with @ground/stage/end or @ground/stage/end/apply.",
                crate::store::MAX_GROUND_STAGE_BYTES,
            ),
        );
        return Ok(());
    }

    if has_chunk {
        let actor = ctx.actor;
        let slice = ctx.args.raw().to_owned();
        let total = {
            let store = ctx
                .w
                .module_state_mut::<TacsimStore>()
                .ok_or_else(|| CmdError::msg(NOT_ENABLED))?;
            let Some(buf) = store.ground_stage_buffers.get_mut(&actor) else {
                return Err(CmdError::msg(
                    "No open ground stage buffer; run @ground/stage/begin first.",
                ));
            };
            if buf.len().saturating_add(slice.len()) > crate::store::MAX_GROUND_STAGE_BYTES {
                store.ground_stage_buffers.remove(&actor);
                return Err(CmdError::msg(format!(
                    "Ground stage buffer exceeded {} bytes; buffer cleared.",
                    crate::store::MAX_GROUND_STAGE_BYTES,
                )));
            }
            buf.push_str(&slice);
            buf.len()
        };
        info(
            ctx,
            format!("Ground stage chunk appended ({total} bytes buffered)."),
        );
        return Ok(());
    }

    if has_end {
        let actor = ctx.actor;
        let buffered = {
            let store = ctx
                .w
                .module_state_mut::<TacsimStore>()
                .ok_or_else(|| CmdError::msg(NOT_ENABLED))?;
            store.ground_stage_buffers.remove(&actor)
        };
        let Some(json) = buffered else {
            return Err(CmdError::msg(
                "No open ground stage buffer; run @ground/stage/begin first.",
            ));
        };
        let draft = crate::ground::GroundDraft::from_json(json.trim())
            .map_err(|e| CmdError::msg(format!("Buffered ground draft JSON is invalid: {e}")))?;
        let staged = crate::ground::stage_in_world(ctx, &draft, has_apply)
            .map_err(|e| CmdError::msg(e.to_string()))?;
        report_staged(ctx, &staged);
        return Ok(());
    }

    if has_stage || has_apply {
        let raw = ctx.args.raw().to_owned();
        let draft = resolve_ground_draft(ctx.w, &raw)?;
        let staged = crate::ground::stage_in_world(ctx, &draft, has_apply)
            .map_err(|e| CmdError::msg(e.to_string()))?;
        report_staged(ctx, &staged);
        return Ok(());
    }

    Err(CmdError::msg(
        "Usage: @ground/stage[/apply] <draft_json | id | preset[:seed][:id]> | @ground/check <...> | @ground/draft <id>",
    ))
}
