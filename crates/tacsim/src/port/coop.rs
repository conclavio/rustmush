//! **The Co-op's First Captain programme** (doc 18 cut IC6; doc 18 §4.1,
//! D-18-6, D-18-21, D-18-23, D-18-24, D-18-25; lead rulings L1–L21 of the IC6
//! brief).
//!
//! A pilot at the Registry & Co-op desk types `+coop/enrol <name>` and, in **one
//! command and one batch**, becomes a First Captain: Ceres Clearing opens their
//! `tacsim.credit` account when they have none (D-18-6), the Co-op First Captain
//! Trust leases them its lowest-id free Dray through the economy's own
//! `offer_lease` + `accept_contract` (rent 1 minor on the Manual clock, D-18-21,
//! L3), the Trust posts the stake as an org actor keyed by the lease
//! (`tacsim.backer.stake/<lease>`), the hull's Hold Stowage gets the pilot's hold
//! vault (L4), the hull takes the pilot's name and keeps its registry mark, and
//! one [`Enrolment`] document records the frozen terms (D-18-24, D-18-25).
//!
//! **The operate gate is the live lease, never this document** (D-18-23, L8):
//! [`live_charter`] reads the economy's contracts and nothing else. The document
//! is the account ledger — one charter per gateway account at a time (D-18-25,
//! L5, as the owner's 2026-11-17 ruling amends "ever"), keyed `tacsim:coop:{account}` so an unreadable one bars only its own
//! account — and the frozen terms a statement reads. Cut IC10 folds sales into
//! it; cut IC13 adds the buyout and graduation. A staff-ended lease is folded
//! into [`EnrolmentStatus::Revoked`] by [`CoopObserver`].
//!
//! Every write of the enrolment follows recovery's rule
//! (`mush-campaign/src/recoverycmd.rs` `try_grant`): every check first, then
//! account → vault id → offer → accept → **post last** → vault record, rename,
//! document (L6). A refusal after the offer ends the lease through
//! `mush_economy::end_lease`; past the post nothing is fallible, so nothing is
//! unwound.

use mush_core::{Attr, CanonicalId, CmdError, Ctx, ObjId, World};
use mush_economy::{
    Account, AccountId, AccountStatus, Amount, AssetEffectKind, ContractId, ContractState,
    ContractStateKind, CreditPolicy, CustodyProvider, CustodyRef, Deliverable, EconomicCause,
    EconomicClock, EconomicContract, EconomicEvent, EconomicSchedule, EconomyObserver, EconomyPlan,
    EconomyStore, GracePolicy, IdempotencyKey, InstrumentId, LeaseKey, LeaseSpec,
    ObligationTemplate, PostOutcome, RequestedLine, Vault, VaultStatus,
};
use mush_org::{OrgId, OrgScopeId, PrincipalId};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::commands::NOT_ENABLED;
use crate::definitions::content::LANE_PACK;
use crate::economy::CREDIT;
use crate::port::apply::{credit_scale, minor_of, room_by_key};
use crate::port::def::{PortDef, ProgrammeDef, room_key};
use crate::port::map::{HullRow, PortMap, PortMapState};
use crate::port::readiness::{
    Binding, LineState, Readiness, ReadinessLine, desk_readiness, report_ports,
};
use crate::port::ship::HULL_CLASS;
use crate::port_tick::Reads;
use crate::store::{TacsimStore, put_enrolment};

/// The verb.
pub const COOP_VERB: &str = "+coop";

/// `+coop`'s help (doc 18 §4.1).
pub const COOP_HELP: &str = "+coop  --  The Belt Carriers' Cooperative's First Captain \
     program. The Co-op stakes a new captain a Dray on a working charter and twenty-five \
     thousand in working cash, takes a share of trading margin over its reference prices, fixed at \
     signing (a quarter; more while a holder of the Kirkwood approach sets it so), until the hull \
     is bought out, and stakes each pilot only once. A Dray that goes a real week (168 IC \
     days at the live 24:1 clock) without a departure goes back to the Co-op; a pilot whose charter \
     ended so, or by +coop/release, may +coop/enroll again for the next free Dray, with no second \
     stake. A charter staff revoke is not renewed. +coop reads the terms and how many Drays are \
     free, anywhere.\n+coop/enroll <name>  sign at the Registry & Co-op desk in Ceres \
     Freeport: Ceres Clearing opens your credit account, the Co-op charters you its next free \
     Dray under the name you give it (its registry mark stays), stakes you, and opens the ship's \
     hold in your name.\n+coop/statement  your charter's terms, its sales and the Co-op's share \
     so far, and your cash against the buyout, anywhere.\n+coop/buyout  at the Registry & Co-op \
     desk with your Dray docked at Ceres: pay the buyout on your papers and the Registry enters \
     the hull in your name.\n+coop/release  at the desk with your Dray docked at Ceres and her \
     cargo hold empty: hand the charter back; the stake stays yours.\n+coop/refit \
     prospector|standard  at the Registry & Co-op desk with your Dray docked at Ceres, her hold \
     empty but for her tank and stores and her bay empty: the Co-op's yard refits her as a Dray-P, a two-rig \
     vehicle bay and an 86 t hold that takes bulk and ore, or back to a standard Dray.";

/// The prefix of every enrolment document (`tacsim:coop:{account}`).
pub const COOP_PREFIX: &str = "tacsim:coop:";

/// The enrolment document's schema version.
pub const ENROLMENT_SCHEMA: u16 = 1;

/// The stake's idempotency namespace (doc 18 §4.1: `tacsim.backer.stake/<lease
/// contract>`).
pub const STAKE_KEY_NAMESPACE: &str = "tacsim.backer.stake";

/// The longest ship name a pilot may give, in bytes.
pub const MAX_HULL_NAME_BYTES: usize = 32;

/// The longest name, mark or laid-up name an enrolment document may carry.
const MAX_ENROLMENT_TEXT_BYTES: usize = 120;

/// **The registrar's line**: doc 18 §4.1's fiction line, with the share a template since doc
/// 50 cut KC.4 (Q-50-7): `{share}` is the share a new enrollment signs at, in words
/// ([`registrar_line`]).
pub const REGISTRAR_LINE: &str = "The Co-op stakes new captains: a Co-op Dray on a working \
     charter, twenty-five thousand in working cash, and {share} of your trading margin to the \
     Co-op until you buy the hull out at the price on your papers. Sell under the Co-op's \
     reference price and the Co-op takes nothing. Go a real week without a departure and the Co-op \
     takes its Dray back; you may charter another, with no second stake.";

/// **A share in words** (doc 50 cut KC.4): `a quarter` for 250‰, `three tenths` for 300‰,
/// `half` for 500‰, else the permille itself.
#[must_use]
pub fn share_words(permille: u32) -> String {
    match permille {
        250 => "a quarter".to_owned(),
        300 => "three tenths".to_owned(),
        500 => "half".to_owned(),
        p => format!("{p}‰"),
    }
}

/// **The registrar's line at a share** ([`REGISTRAR_LINE`] filled).
#[must_use]
pub fn registrar_line(permille: u32) -> String {
    REGISTRAR_LINE.replace("{share}", &share_words(permille))
}

/// **The share a new enrollment signs at now** (doc 50 cut KC.4, Q-50-7): the Kirkwood
/// approach's holder's `coop_share_permille` when its terms row sets one, else the programme's
/// own share. Frozen on the enrollment at signing.
#[must_use]
pub fn signing_share_permille(w: &World, programme_share: u32) -> u32 {
    crate::space::duty::live_terms(w)
        .and_then(|terms| terms.row)
        .and_then(|row| row.coop_share_permille)
        .map_or(programme_share, u32::from)
}

/// The Co-op desk officer who countersigns (18a §4; doc 18 §2 step 4).
pub const COUNTERSIGN: &str = "Ilse Oduya-Brandt";

/// Who opens a new captain's account (D-18-6).
pub const ACCOUNT_OPENER: &str = "Ceres Clearing";

/// The Yard's new-Dray comparator, major units (doc 18 §4.1; 18a C05's lay
/// board).
pub const NEW_DRAY_MAJOR: u64 = 120_000;

/// The description a chartered hull takes when it has none (lead ruling L10),
/// `{mark}` replaced.
pub const HULL_DESC_TEMPLATE: &str = "A Dray-class bulk hauler, {mark}, cradled with its \
     umbilicals slack: blunt, gray and webbed with reaction-mass hoses.";

/// The programme is not on this world.
pub const NOT_OPEN_HERE: &str = "The Co-op's program is not open on this world.";
/// `+coop/enrol` with no name.
pub const NAME_USAGE: &str = "Usage: +coop/enroll <a name for your ship>";
/// The gateway account is unknown (fail closed).
pub const NO_ACCOUNT_MATCH: &str =
    "The Registry cannot match you to an account, so the Co-op cannot enroll you.";
/// One charter per gateway account at a time (D-18-25, as the owner's 2026-11-17 ruling amends
/// it: a recalled pilot may charter again, so the account holds one charter at a time, not one
/// ever).
pub const ENROLLED_ONCE: &str =
    "The Registry already has you on its books: the Co-op charters each pilot one Dray at a time.";
/// **A graduate at the desk** (the owner's 2026-11-17 ruling): the programme is for captains
/// with no hull, and a graduate owns theirs.
pub const GRADUATED_ONCE: &str =
    "You bought your Dray out: the Co-op charters only captains who have no hull of their own.";
/// **A staff-revoked charter is final** (the owner's 2026-11-17 ruling keeps staff's word):
/// `{name}`, `{mark}`.
pub const REVOKED_FINAL: &str =
    "Staff revoked your charter of the {name} ({mark}); the Co-op does not charter you again.";
/// **A recalled charter whose hull is not back yet** (the owner's 2026-11-17 ruling): the old
/// hull goes back first, so the account never holds two. `{name}`, `{mark}`.
pub const RECHARTER_WAIT: &str =
    "The Co-op has not yet taken back the {name} ({mark}); charter again once she is in its pool.";
/// **The way back** (the owner's 2026-11-17 ruling): told with every recall a pilot may come
/// back from, and on `+coop` after one. `{office}`, `{port}`.
pub const RECHARTER_HINT: &str =
    "To fly again, charter another Dray: +coop/enroll <ship name> at the {office} in {port}.";
/// **The terms line's last clause** (the owner's 2026-11-17 ruling): the stake is paid once
/// per account, and the account holds one charter at a time.
pub const TERMS_ONE_AT_A_TIME: &str = "one stake per pilot, and one Dray at a time.";
/// **A re-charter's terms line** (the owner's 2026-11-17 ruling: the stake is paid only once):
/// `{buyout}`, `{countersign}`.
pub const RECHARTERED_TERMS: &str = "No second stake: the Co-op stakes a captain once. Buyout {buyout}. {countersign} countersigns.";
/// The account's enrolment document does not read.
pub const BOOKS_UNREADABLE: &str =
    "The Co-op's books for your account cannot be read right now. Ask staff to look at them.";
/// The readiness gate is shut (L1).
pub const NOT_OPEN: &str = "The Co-op is not enrolling yet: the program is still being set up.";
/// A ship name the Registry refuses.
pub const BAD_NAME: &str = "A ship's name is 1 to 32 letters, digits, spaces, hyphens, \
     apostrophes or full stops, starting with a letter.";
/// A ship name already on the register.
pub const NAME_TAKEN: &str = "The Registry already lists a Dray by that name.";
/// No hull is free: the first sentence of either of [`no_hull`]'s two texts.
pub const NO_HULL: &str = "The Co-op has no Dray free to charter.";
/// **Doc 39 cut IN.10 (Q-39-34)**: no free hull and no Dray on order, because the Trust's
/// account does not yet cover a yard order.
pub const NO_HULL_UNFUNDED: &str = "The Trust has no Dray free and cannot yet fund one.";
/// **Doc 39 cut IN.10 (Q-39-34)**: no free hull, a Dray on order: `{port}` the yard's port,
/// `{days}` the IC days until she is due at the programme port.
pub const NO_HULL_ON_ORDER: &str =
    "The Trust has a Dray on order at {port}, due at Ceres in {days} IC days.";
/// The programme's capital is at its floor.
pub const NO_CAPITAL: &str = "The Co-op's program has no capital left to stake a new captain.";
/// An enrolment step that should not fail did (lead ruling L16: the text
/// promises only that no charter stands).
pub const FAILED: &str =
    "The Registry could not complete your enrollment; your charter was not signed.";
/// No live charter and no ended one.
pub const NO_CHARTER: &str = "You hold no charter.";

/// **A charter whose document is dark** (lead ruling L21): the hull's current
/// name and mark replace `{name}` and `{mark}`.
pub const CHARTER_BOOKS_DARK: &str = "Your charter: the {name} ({mark}); the Co-op's books for \
     your account cannot be read right now.";

/// **A charter on the books whose lease is not in force** (D-18-23: the lease is
/// the operate gate, the document only the record): the pilot's own `Active`
/// enrolment with no live charter — the lease disputed, or ended without the
/// observer's fold reaching the document. `{name}` and `{mark}` are the
/// enrolment's.
pub const CHARTER_NOT_IN_FORCE: &str = "Your charter of the {name} ({mark}) is not in force.";

/// `+coop`'s charter line for a graduate (doc 18 cut IC13): `{name}`, `{mark}`.
pub const GRADUATED_LINE: &str =
    "Your hull: the {name} ({mark}), graduated: bought out, and the Co-op's lay has ended.";
/// `+coop`'s charter line while a buyout is entered (doc 18 cut IC13).
pub const BUYOUT_PENDING_LINE: &str = "Your buyout of the {name} ({mark}) is being entered.";

/// **`tacsim:coop:{account}`** — the one key of one gateway account's
/// enrolment (lead ruling L5; the `tacsim:tutorial:` precedent). Never logged:
/// its tail is the account's canonical hash.
#[must_use]
pub fn enrolment_key(account: mush_core::AccountId) -> SmolStr {
    SmolStr::new(format!("{COOP_PREFIX}{}", account.canonical_hash()))
}

/// **The stake's key** — `tacsim.backer.stake/<lease contract id>` (doc 18
/// §4.1): contract-scoped, so a replay of the same enrolment is `AlreadyPosted`.
#[must_use]
pub fn stake_key(lease: ContractId) -> IdempotencyKey {
    IdempotencyKey::new(STAKE_KEY_NAMESPACE, lease.0.to_string())
}

/// **Where an enrolment stands.** `Active` and `Revoked` are written in cut IC6;
/// `BuyoutPending` and `Graduated` are cut IC13's (the observer already honours
/// `BuyoutPending`, doc 18 §4.1).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum EnrolmentStatus {
    /// The charter is in force.
    Active,
    /// A buyout is under way (cut IC13).
    BuyoutPending,
    /// The hull was bought out (cut IC13).
    Graduated,
    /// The charter ended without a buyout (staff cancel, cut IC13's recall).
    Revoked,
}

/// **Why an enrolment ended** (doc 18 cut IC13, lead ruling L6): one cause carries
/// graduation, release, dormancy, revocation (with its staff attribution) and a
/// lease ended elsewhere.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case", deny_unknown_fields)]
pub enum EndCause {
    /// The buyout settled (status Graduated).
    BoughtOut,
    /// `+coop/release`.
    Released,
    /// The tick's dormancy recall.
    Dormant,
    /// `@coop/revoke`: the staff member and their words.
    Revoked {
        /// The staff member.
        by: ObjId,
        /// Their reason, 1..=[`MAX_REVOKE_WHY_BYTES`] bytes.
        why: String,
    },
    /// The lease ended outside the programme's verbs (staff `@contract/cancel`, an
    /// attestation, a re-lease that could not be made): the IC6 observer's fold.
    LeaseEnded,
}

/// The longest reason `@coop/revoke` records (doc 18 cut IC13).
pub const MAX_REVOKE_WHY_BYTES: usize = 200;

/// **One gateway account's enrolment** (doc 18 §4.1; D-18-24, D-18-25): the
/// account ledger and the frozen terms. Bounded and whole-document; strict on
/// the wire.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Enrolment {
    /// [`ENROLMENT_SCHEMA`].
    pub schema: u16,
    /// The gateway account: the key.
    pub account: mush_core::AccountId,
    /// The character who enrolled.
    pub pilot: ObjId,
    /// The programme (`coop.first_captain`).
    pub programme: CanonicalId,
    /// The port map's pack.
    pub pack: CanonicalId,
    /// The port entry (`ceres_port`).
    pub entry: CanonicalId,
    /// The chartered hull.
    pub hull: ObjId,
    /// Its registry mark (`FPC-D-0401`).
    pub mark: String,
    /// The name it was laid up under (`Slack Water`).
    pub laid_up_name: String,
    /// The name the pilot gave it (`Salt Moth`).
    pub name: String,
    /// The lease, `ContractId.0`.
    pub lease: u64,
    /// The hold vault, `VaultId.0`.
    pub vault: u64,
    /// The pilot's `tacsim.credit` account, `AccountId.0`.
    pub credit_account: u64,
    /// The stake, minor units.
    pub stake_minor: i64,
    /// The Co-op's share of trading margin, frozen at signing (D-18-24).
    pub share_permille: u32,
    /// The buyout price, frozen at signing (D-18-25), minor units.
    pub buyout_minor: i64,
    /// When it was signed (`World::now`).
    pub enrolled_at: i64,
    /// Where it stands.
    pub status: EnrolmentStatus,
    /// The real second the current lease came into force: `enrolled_at` at signing;
    /// a re-lease after a refunded buyout moves it (cut IC13). The dormancy clock starts here.
    pub leased_at: i64,
    /// The buyout contract (`ContractId.0`) from `+coop/buyout` on; kept after graduation.
    pub buyout: Option<u64>,
    /// The real second the enrolment became `Graduated` or `Revoked`.
    pub ended_at: Option<i64>,
    /// Why it ended.
    pub ended: Option<EndCause>,
    /// Sales folded so far (cut IC10).
    #[serde(default)]
    pub sales: u32,
    /// Trading margin folded so far, minor units (cut IC10).
    #[serde(default)]
    pub margin_minor: i64,
    /// The Co-op's share paid so far, minor units (cut IC10).
    #[serde(default)]
    pub shares_minor: i64,
}

impl Enrolment {
    /// The document's own invariants (the loader runs it; a failure is an
    /// unreadable document).
    ///
    /// # Errors
    ///
    /// The first invariant broken, as a sentence.
    pub fn check(&self) -> Result<(), String> {
        if self.schema != ENROLMENT_SCHEMA {
            return Err(format!("schema {} is not {ENROLMENT_SCHEMA}", self.schema));
        }
        for (field, text) in [
            ("mark", &self.mark),
            ("name", &self.name),
            ("laid_up_name", &self.laid_up_name),
        ] {
            if text.is_empty() || text.len() > MAX_ENROLMENT_TEXT_BYTES {
                return Err(format!(
                    "{field} must be 1..={MAX_ENROLMENT_TEXT_BYTES} bytes"
                ));
            }
        }
        if self.stake_minor <= 0 || self.buyout_minor <= 0 {
            return Err("stake_minor and buyout_minor must be positive".to_owned());
        }
        if self.share_permille > 1_000 {
            return Err(format!(
                "share_permille {} is over 1000",
                self.share_permille
            ));
        }
        if self.margin_minor < 0 || self.shares_minor < 0 {
            return Err("the sale counters must not be negative".to_owned());
        }
        // Cut IC13: the lease stamp, the buyout and the end.
        if self.leased_at < self.enrolled_at {
            return Err("leased_at must not be before enrolled_at".to_owned());
        }
        if self.ended_at.is_some() != self.ended.is_some() {
            return Err("ended_at and ended are set together".to_owned());
        }
        let over = matches!(
            self.status,
            EnrolmentStatus::Graduated | EnrolmentStatus::Revoked
        );
        if self.ended.is_some() != over {
            return Err("an enrollment carries an end iff it is graduated or revoked".to_owned());
        }
        match (&self.status, &self.ended) {
            (EnrolmentStatus::Graduated, Some(EndCause::BoughtOut)) => {}
            (EnrolmentStatus::Graduated, _) => {
                return Err("a graduated enrollment ended bought out".to_owned());
            }
            (_, Some(EndCause::BoughtOut)) => {
                return Err("only a graduated enrollment ended bought out".to_owned());
            }
            _ => {}
        }
        if matches!(
            self.status,
            EnrolmentStatus::Graduated | EnrolmentStatus::BuyoutPending
        ) && self.buyout.is_none()
        {
            return Err("a buyout pending or graduated names its buyout contract".to_owned());
        }
        if let Some(EndCause::Revoked { why, .. }) = &self.ended
            && (why.is_empty() || why.len() > MAX_REVOKE_WHY_BYTES)
        {
            return Err(format!(
                "a revocation's reason must be 1..={MAX_REVOKE_WHY_BYTES} bytes"
            ));
        }
        Ok(())
    }
}

/// **One account's enrolment, as the store holds it** (lead ruling L5).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum EnrolmentState<'a> {
    /// No key claims the account.
    Absent,
    /// The document read.
    Present(&'a Enrolment),
    /// A key claims the account but its body did not read: it bars
    /// re-enrolment and staff repair it.
    Unreadable,
}

// ---- resolution ---------------------------------------------------------------

/// **The programme's port**, resolved as the readiness report resolves it.
#[derive(Clone, Debug)]
pub struct ProgrammePort<'a> {
    /// The port map's pack (the lane).
    pub pack: CanonicalId,
    /// The port entry.
    pub entry: CanonicalId,
    /// The entry.
    pub def: &'a PortDef,
    /// Its programme block.
    pub programme: &'a ProgrammeDef,
    /// Its map.
    pub map: &'a PortMap,
}

impl ProgrammePort<'_> {
    /// The programme org's map row.
    fn trust_row(&self) -> Option<&crate::port::PortOrgRow> {
        self.map.orgs.get(&self.programme.org)
    }

    /// The Trust as a principal.
    #[must_use]
    pub fn trust(&self) -> Option<PrincipalId> {
        self.trust_row()
            .map(|row| PrincipalId::Organization(OrgId(row.org)))
    }

    /// The Trust's programme account.
    #[must_use]
    pub fn trust_account(&self) -> Option<AccountId> {
        self.trust_row().and_then(|row| row.account).map(AccountId)
    }

    /// The Trust's root scope.
    #[must_use]
    pub fn trust_scope(&self) -> Option<OrgScopeId> {
        self.trust_row().map(|row| OrgScopeId(row.root_scope))
    }
}

/// **The programme's port** (doc 18 §4.1): through the readiness report's lane
/// pack, the first port entry (pack order) with a `programme` whose map is
/// present. `None` on a world with no such port.
#[must_use]
pub fn programme_port(w: &World) -> Option<ProgrammePort<'_>> {
    programme_ports(w)
        .into_iter()
        .find(|p| p.programme.id.as_str() == "coop.first_captain")
}

/// Checked programmes in the applied lane, including the independently titled Fleet hull.
pub fn programme_ports(w: &World) -> Vec<ProgrammePort<'_>> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let Ok(lane) = CanonicalId::new(LANE_PACK) else {
        return Vec::new();
    };
    let (_, ports) = report_ports(store, w);
    ports
        .into_iter()
        .filter_map(|(entry, def)| {
            let programme = def.programme.as_ref()?;
            match store.port_map(&lane, &entry) {
                PortMapState::Present(map) => Some(ProgrammePort {
                    pack: lane.clone(),
                    entry,
                    def,
                    programme,
                    map,
                }),
                _ => None,
            }
        })
        .collect()
}

/// The port's player-facing name: the IC-return table's row for its venue,
/// else the venue id.
#[must_use]
pub fn port_name(def: &PortDef) -> String {
    // Doc 20 cut SM.2 (decision 14): a site's name is its location's label (a pack
    // rule), so it is named with no pack in hand.
    if let Some(site) = &def.site {
        return site.name.clone();
    }
    crate::ic_return::PORTS
        .iter()
        .find(|port| port.id == def.venue.as_str())
        .map_or_else(|| def.venue.to_string(), |port| port.name.to_owned())
}

/// Whether `obj` is live: present and not `GOING`.
fn live(w: &World, obj: ObjId) -> bool {
    w.get(obj)
        .is_some_and(|o| !o.flags.contains(mush_core::Flags::GOING))
}

/// An object's own name, unadorned.
pub(crate) fn name_of(w: &World, obj: ObjId) -> String {
    w.get(obj).map_or_else(String::new, |o| o.name.clone())
}

/// Whether `c` pledges `hull` as `trust`'s collateral.
fn pledges(c: &EconomicContract, trust: &PrincipalId, hull: ObjId) -> bool {
    c.consent.terms.deliverables.iter().any(|d| {
        matches!(
            d,
            Deliverable::Collateral { object, from } if *object == hull && from == trust
        )
    })
}

/// **The Trust's live lease on one hull** (`live_lease_on`'s shape,
/// `mush-campaign/src/recovery.rs`): non-terminal, issued by `trust`, pledging
/// `hull` as the Trust's collateral and creating an obligation. The free-hull
/// rule and the readiness hulls line read it (L8).
#[must_use]
pub fn trust_lease_on<'a>(
    w: &'a World,
    trust: &PrincipalId,
    hull: ObjId,
) -> Option<&'a EconomicContract> {
    w.module_state::<EconomyStore>()?
        .snapshot()
        .live_contracts()
        .find(|c| {
            !c.state.is_terminal()
                && c.issuer == *trust
                && pledges(c, trust, hull)
                && mush_economy::is_lease_shaped(c)
        })
}

/// **The tenant of a lease**: its first object party that is not the issuer
/// (`hull_line`'s extraction, factored for doc 18 cut IC9).
#[must_use]
pub(crate) fn lease_tenant(lease: &EconomicContract) -> Option<ObjId> {
    lease.consent.parties.iter().find_map(|party| match party {
        PrincipalId::Object(obj) if *party != lease.issuer => Some(*obj),
        _ => None,
    })
}

/// **The tenant of a programme hull's live Trust lease** (doc 18 cut IC9): who the
/// carrier hooks tell, when they are not connected, that the hull passed a waypoint
/// or docked. `None` for a hull with no live Trust lease, or off the programme.
#[must_use]
pub fn charter_tenant(w: &World, hull: ObjId) -> Option<ObjId> {
    let trust = programme_port(w)?.trust()?;
    lease_tenant(trust_lease_on(w, &trust, hull)?)
}

/// **A live charter**: the lease and the hull it pledges.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Charter {
    /// The lease.
    pub contract: ContractId,
    /// The hull.
    pub hull: ObjId,
}

/// **The operate gate** (D-18-23; lead ruling L8): an `Active` lease from the
/// programme's Trust that names `pilot` among its parties and pledges one of
/// the programme port's hulls as the Trust's collateral — the lowest contract id
/// if several. **Never reads the enrolment document.** It looks among the pilot's own live
/// contracts, so it costs what they have under way.
#[must_use]
pub fn live_charter(w: &World, pilot: ObjId) -> Option<Charter> {
    let port = programme_port(w)?;
    let trust = port.trust()?;
    let tenant = PrincipalId::Object(pilot);
    w.module_state::<EconomyStore>()?
        .snapshot()
        .contracts_of(&tenant, false)
        .filter(|c| c.state == ContractState::Active && c.issuer == trust)
        .filter_map(|c| {
            c.consent
                .terms
                .deliverables
                .iter()
                .find_map(|pledge| match pledge {
                    Deliverable::Collateral { object, from }
                        if *from == trust && row_of(w, &port, *object).is_some() =>
                    {
                        Some(Charter {
                            contract: c.id,
                            hull: *object,
                        })
                    }
                    _ => None,
                })
        })
        .min_by_key(|charter| charter.contract)
}

/// How a pilot holds a programme hull (cut IC13).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Standing {
    /// A live Trust lease: the charter.
    Charter(ContractId),
    /// The pilot holds the hull's title: a graduate.
    Title,
    /// Current economic assignment of a Concord Fleet hull.
    Fleet,
}

/// **Who may operate** (D-18-23, cut IC13): the hull a pilot commands and on what standing.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Helm {
    /// The hull.
    pub hull: ObjId,
    /// The charter or the title.
    pub standing: Standing,
}

/// Whether `hull`'s asset is `Active` and titled to `owner`.
pub(crate) fn titled_to(w: &World, hull: ObjId, owner: &PrincipalId) -> bool {
    w.module_state::<EconomyStore>()
        .and_then(|economy| economy.snapshot().asset(hull))
        .is_some_and(|asset| {
            asset.lifecycle == mush_economy::AssetLifecycle::Active && asset.title_owner == *owner
        })
}

/// **The operate gate after graduation** (D-18-23 read with cut IC13's lead ruling 2b):
/// the live charter when there is one (never the document), else the lowest-id hull of
/// the programme port's map whose asset is `Active` and titled to `Object(pilot)`.
#[must_use]
pub fn helm_of(w: &World, pilot: ObjId) -> Option<Helm> {
    if let Some(hull) = crate::relay_mobile::assigned_hull(w, pilot) {
        return Some(Helm {
            hull,
            standing: Standing::Fleet,
        });
    }
    // Doc 39 cut IN.10 (Q-39-34): a house's DARK helm reaches the one hull its ferry sails, on
    // `Fleet`'s precedent of a helm without a charter (so no mining service or refit).
    if let Some(hull) = crate::port::pools::ferry_hull(w, pilot) {
        return Some(Helm {
            hull,
            standing: Standing::Fleet,
        });
    }
    // Doc 48 unit EX.10: a hauling house's DARK helm sails its one hull, on the ferry's footing.
    if let Some(hull) = crate::port::hauler::hauler_hull(w, pilot) {
        return Some(Helm {
            hull,
            standing: Standing::Fleet,
        });
    }
    if let Some(charter) = live_charter(w, pilot) {
        return Some(Helm {
            hull: charter.hull,
            standing: Standing::Charter(charter.contract),
        });
    }
    // Doc 39 cut IN.9 (§4.13): then a commissioned hull titled to the pilot or to an
    // organization they act for, lowest id first — after every programme row.
    programme_titles(w, pilot)
        .into_iter()
        .min()
        .or_else(|| crate::port::owned::helm_hulls(w, pilot).into_iter().min())
        .map(|hull| Helm {
            hull,
            standing: Standing::Title,
        })
}

/// Every programme hull titled to `pilot`, in hull order: those among what they hold title to.
pub(crate) fn programme_titles(w: &World, pilot: ObjId) -> Vec<ObjId> {
    let (Some(port), Some(economy)) = (programme_port(w), w.module_state::<EconomyStore>()) else {
        return Vec::new();
    };
    economy
        .snapshot()
        .assets_of(&PrincipalId::Object(pilot))
        .filter(|asset| asset.lifecycle == mush_economy::AssetLifecycle::Active)
        .map(|asset| asset.object)
        .filter(|hull| row_of(w, &port, *hull).is_some())
        .collect()
}

/// **Every hull whose hold `actor` may trade from** (doc 48 cut EX.1b; Q-48-49, doc 48b G-6):
/// [`helm_of`]'s every candidate, not only its first — the fleet hull, the ferry, the live
/// charter, every programme row titled to them and every commissioned hull they may take out —
/// each its hold's officer may trade (`owned::may_trade_hold`), in id order, once each.
#[must_use]
pub fn trade_hulls(w: &World, actor: ObjId) -> Vec<ObjId> {
    let mut hulls: Vec<ObjId> = Vec::new();
    hulls.extend(crate::relay_mobile::assigned_hull(w, actor));
    hulls.extend(crate::port::pools::ferry_hull(w, actor));
    // Doc 48 unit EX.10: a hauling house's helm trades the hold of the hull it sails.
    hulls.extend(crate::port::hauler::hauler_hull(w, actor));
    hulls.extend(live_charter(w, actor).map(|charter| charter.hull));
    hulls.extend(programme_titles(w, actor));
    hulls.extend(crate::port::owned::helm_hulls(w, actor));
    hulls.sort_unstable();
    hulls.dedup();
    hulls.retain(|hull| crate::port::owned::may_trade_hold(w, *hull, actor));
    hulls
}

/// A mining service uses the hull's current stowage-backed hold, never the vault
/// remembered by an old charter. New services require a live hold owned by the
/// requesting pilot; returns remain governed by their own rig lease instead.
pub(crate) fn mining_hold(
    w: &World,
    pilot: ObjId,
    view: &crate::port::ship::HullView<'_>,
) -> Option<mush_economy::VaultId> {
    let id = crate::port::ship::hold_vault(w, view)?;
    let vault = w.module_state::<EconomyStore>()?.snapshot().vault(id)?;
    (vault.status == VaultStatus::Active && vault.owner == PrincipalId::Object(pilot)).then_some(id)
}

/// **Who commands a programme hull**: its live charter's tenant, else the `Object`
/// title holder of a programme-map or owned-register hull. `None` for a laid-up Trust hull.
#[must_use]
pub fn helm_holder(w: &World, hull: ObjId) -> Option<ObjId> {
    if crate::relay_mobile::fleet_hull(w) == Some(hull) {
        return crate::relay_mobile::commander(w, hull);
    }
    // Doc 41 cut RS.6b: a recovery house's own hulls are flown by its dispatcher.
    if let Some(dispatcher) = crate::port::house::house_of(w, hull) {
        return Some(dispatcher);
    }
    if let Some(tenant) = charter_tenant(w, hull) {
        return Some(tenant);
    }
    // A programme row, or (doc 38a/b F-06) any hull of the owned-hull register — a
    // yard-commissioned carrier included: its title holder commands it when no charter does.
    if crate::port::owned::owned(w, hull).is_none() {
        let port = programme_port(w)?;
        row_of(w, &port, hull)?;
    }
    let asset = w.module_state::<EconomyStore>()?.snapshot().asset(hull)?;
    match &asset.title_owner {
        PrincipalId::Object(owner) if asset.lifecycle == mush_economy::AssetLifecycle::Active => {
            Some(*owner)
        }
        // Doc 47 cut CO.9: an organization's commissioned ship is commanded by the member
        // flying her, while they still may.
        PrincipalId::Organization(_) => crate::port::owned::org_flyer(w, hull)
            .filter(|flyer| crate::port::owned::may_take_out(w, hull, *flyer)),
        _ => None,
    }
}

/// **Whether a stowage's hold is still someone's** (doc 18 cut IC13; reviewer F1): a
/// vault on the stowage that is **not** an `Active` vault owned by the Trust. No vault
/// at all, or the Trust's own Active vault (a recalled hull's re-homed hold, L5), is
/// not held; a vault owned by anyone else, or a Trust vault in any other status, is.
/// [`hull_is_free`] and the readiness hulls line read this one predicate.
#[must_use]
pub(crate) fn stowage_held(economy: &EconomyStore, trust: &PrincipalId, stowage: ObjId) -> bool {
    economy
        .snapshot()
        .vault_by_backing(&CustodyRef::SpatialInterior(stowage))
        .is_some_and(|vault| !(vault.owner == *trust && vault.status == VaultStatus::Active))
}

/// **Whether a hull may be chartered** (`next_loaner`'s rule made concrete,
/// lead ruling L9): live; its asset `Active` and titled to the Trust; no live
/// Trust lease on it; `Direct` on the programme port's own domain and not under
/// way; its airlock and stowage recorded; and its stowage not `stowage_held` —
/// no vault, or the Trust's own Active vault, which cut IC13's recall leaves
/// behind (the next enrolment re-owns it).
#[must_use]
pub fn hull_is_free(w: &World, port: &ProgrammePort<'_>, row: &HullRow) -> bool {
    let hull = ObjId(row.hull);
    let Some(trust) = port.trust() else {
        return false;
    };
    let Some(store) = w.module_state::<TacsimStore>() else {
        return false;
    };
    let Some((interior, _)) = crate::port::hull::hull_spec(store, port.programme) else {
        return false;
    };
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let titled = economy.snapshot().asset(hull).is_some_and(|asset| {
        asset.lifecycle == mush_economy::AssetLifecycle::Active && asset.title_owner == trust
    });
    let docked = matches!(
        (mush_sim::pose_of(w, hull), port.map.domain),
        (Some((domain, _)), Some(home)) if domain.0 == home
    );
    let under_way = w
        .module_state::<mush_sim::JourneyBook>()
        .is_some_and(|book| book.under_way(hull));
    if !row.rooms.contains_key(&interior.space) {
        return false;
    }
    let Some(stowage) = row.rooms.get(&interior.store) else {
        return false;
    };
    let backed = stowage_held(economy, &trust, ObjId(*stowage));
    live(w, hull)
        && titled
        && trust_lease_on(w, &trust, hull).is_none()
        && docked
        && !under_way
        && !backed
        // Doc 18 cut IC14 row 11 (lead ruling L17): the desk never lends a hull whose
        // sailing papers do not read (or that has a passage filed).
        && !crate::port::voyage::voyage_blocks(w, hull)
}

/// **Every free hull**, ascending hull id; the next loaner is the first.
///
/// Doc 39 cut IN.10 (§4.7, Q-39-34): the programme rows, then the Trust's built hulls of the
/// programme's unit — register rows (`crate::port::owned`) the house ferry brought home — under
/// the same [`hull_is_free`] rule. A built hull is never a programme row, so the pool of eight
/// stays the seed and the applier's preflight never sees a ninth. They are looked for among what
/// the Trust holds title to, which a free hull must be, and not in the register of every yard's.
#[must_use]
pub fn free_hulls<'a>(w: &'a World, port: &ProgrammePort<'a>) -> Vec<&'a HullRow> {
    let (Some(trust), Some(economy)) = (port.trust(), w.module_state::<EconomyStore>()) else {
        return Vec::new();
    };
    let mut rows: Vec<&'a HullRow> = economy
        .snapshot()
        .assets_of(&trust)
        .filter_map(|asset| row_of(w, port, asset.object))
        .filter(|row| hull_is_free(w, port, row))
        .collect();
    rows.sort_by_key(|row| row.hull);
    rows
}

/// **`+coop/enrol`'s refusal with no hull free** (doc 39 cut IN.10, Q-39-34): [`NO_HULL`], then
/// which it is — a Dray on order and the IC days until she is due at Ceres
/// ([`NO_HULL_ON_ORDER`]), else [`NO_HULL_UNFUNDED`].
#[must_use]
pub fn no_hull(w: &World, port: &ProgrammePort<'_>) -> String {
    let second = match crate::port::pools::next_due(w, &port.programme.org) {
        Some(due) => NO_HULL_ON_ORDER
            .replace("{port}", &due.port)
            .replace("{days}", &due.days.to_string()),
        None => NO_HULL_UNFUNDED.to_owned(),
    };
    format!("{NO_HULL} {second}")
}

/// **Whether a readiness line's binding gates `+coop/enrol`** (doc 18 cut IC12;
/// §4.7 "IC12 lands the full report and the gate over all of it", read with
/// D-18-50). Every binding gates but the sky. The match is exhaustive and has no
/// catch-all arm on purpose: a binding a later cut adds must be placed here by
/// hand, so no new line is ever silently ungated. Which **states** of a gated
/// line shut the desk is [`shuts`]'s question: since cut P-B the `Bids` line
/// gates on Missing alone (Q-18-60, R10).
#[must_use]
pub const fn gated(binding: Binding) -> bool {
    match binding {
        Binding::Lane
        | Binding::Rate
        | Binding::Treasury
        | Binding::Map
        | Binding::Rooms
        | Binding::Domain
        | Binding::Org
        | Binding::Programme
        | Binding::Hulls
        | Binding::Pools
        | Binding::Listings
        | Binding::Bids
        | Binding::MarketFacts
        | Binding::InventoryFacts => true,
        // D-18-50: the readiness gate checks the world rate and reports the sky; it
        // never gates on it.
        Binding::Sky => false,
        // Doc 18 §9 risk 19, cut IC14 (proposed Q-18-72): the mirror's headroom is
        // reported and paged, never gated, in D-18-50's sky manner; an actually
        // incomplete mirror closes enrolment through the `InventoryFacts` line.
        Binding::Markers => false,
        // Doc 20 Q-20-12 (cut SM.1): mining's key closes no trade-run desk; the
        // geology line is reported, never gated, in D-18-50's sky manner.
        Binding::Geology => false,
        // Doc 20 cut SM.2: a site's block places and clerk are reported, never
        // gated (the geology precedent); and every line of a site's port is
        // ungated by `enrol_gate` (lead override 3).
        Binding::Site => false,
        // Doc 20 cut SM.3a: a lessor's rig pool (and every programme hull's refit
        // bay) is reported, never gated — mining content never closes the trade-run
        // desk (the SM.1/SM.2 rule).
        Binding::Vehicles => false,
        // Doc 20 cut SM.5: the prospecting licence is reported, never gated — mining
        // content never closes the trade-run desk (the SM.1–SM.3a rule).
        Binding::Licence => false,
        // Doc 20 cut SM.12a: a mill's ledger is reported, never gated; its fault closes the
        // desk only through the gated Listings line of the good it makes (D15).
        Binding::Mill => false,
        // Doc 20 cut SM.12b: a yard's dispatcher is reported, never gated — the house's drones
        // never close the trade-run desk (the SM.1–SM.12a rule; D11).
        Binding::Dispatch => false,
    }
}

/// **Whether one readiness line shuts `+coop/enrol`** (doc 18 Q-18-60, the owner's
/// third-round ruling R10 of 2026-10-18; cut P-B): a line whose binding is
/// [`gated`] and whose state is not Ready — except the `Bids` line, which shuts the
/// desk on **Missing alone**. A hand-withdrawn or apply-waiting bid ("no bid is
/// posted", "lapsed; it waits for the next apply") is a programme that is not set
/// up, and closes enrolment; a bid whose house cannot fund one unit ("not buying
/// until its capital settles") or that the clerk is re-posting ("lapsed; the clerk
/// posts it again") is ordinary play, reads Pending on the report and never closes
/// the desk world-wide. The sales against such a house skip with the executor's
/// `HOUSE_CANNOT_PAY_SKIP`, as they did before IC12, and the port tick pages staff
/// once a boot while a house cannot fund a tonne (`port_tick::funds_pages`).
#[must_use]
pub fn shuts(line: &ReadinessLine) -> bool {
    if !gated(line.binding) {
        return false;
    }
    match line.binding {
        Binding::Bids => line.state == LineState::Missing,
        _ => line.state != LineState::Ready,
    }
}

/// **The enrolment gate** (lead ruling L1; doc 18 §4.7 "IC12 lands the full report
/// and the gate over all of it", read with D-18-50; cut IC12 lead ruling L5): the
/// first line that [`shuts`] the desk — every line of the report but the sky, which
/// D-18-50 keeps reported and never gated, in every state but Ready; the `Bids`
/// line on Missing alone (cut P-B, Q-18-60).
///
/// Since cut IC12 Treasury and Bids gate too (IC8's lead ruling L8 reported Bids
/// without gating them, a deferral to this cut): a missing treasury account, or a
/// hand-withdrawn or apply-waiting bid, closes enrolment; a lapsed bid the clerk
/// re-posts, or a bid whose house cannot fund a tonne, reads Pending and (since cut
/// P-B) leaves the desk open, unlike a Pending Listings line (seeded stock the arm
/// has not listed yet), which closes it; an exhausted bid (quantity 0, "not buying")
/// reads Ready. The Listings line compares the listing's quantity `q` with the net pool,
/// the storefront's pool `p` less the units its mills made and the clerk has not listed
/// yet (`u`, doc 20 cut SM.12a), and the draw mirror's lag is inside Ready (`q ≤ p − u ≤
/// q + undrawn`): milled stock not yet listed reads Ready with its clause and never
/// closes the desk. [`Readiness::summary`] still reports every line, so a flagged sky or a
/// pending bid reads "Not ready" on `@tacsim/port status` while enrolment is open.
/// A player never sees the failing line: `+coop/enrol` logs it and answers
/// [`NOT_OPEN`].
///
/// **Doc 20 cut SM.2 (lead override 3)**: no line of a mining site's port
/// ([`Readiness::sites`]) shuts the desk — its Map, Rooms, Domain and Site lines are
/// reported and never gated, so mining content cannot close the trade run's front
/// door; a departure to a site that is not ready is refused at planning instead
/// (`SITE_CLOSED`).
///
/// # Errors
///
/// The first failing line.
pub fn enrol_gate(r: &Readiness) -> Result<(), &ReadinessLine> {
    let site_line = |line: &ReadinessLine| line.port.as_ref().is_some_and(|p| r.sites.contains(p));
    match r.lines.iter().find(|line| !site_line(line) && shuts(line)) {
        Some(line) => Err(line),
        None => Ok(()),
    }
}

/// The name with its runs of spaces collapsed and its ends trimmed.
fn normalize_name(raw: &str) -> String {
    raw.split(' ')
        .filter(|part| !part.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

/// The name's shape alone (no world): 1..=[`MAX_HULL_NAME_BYTES`] bytes of
/// ASCII letters, digits, space, `'`, `-` and `.`, starting with a letter.
fn name_shape_ok(name: &str) -> bool {
    !name.is_empty()
        && name.len() <= MAX_HULL_NAME_BYTES
        && name.chars().next().is_some_and(|c| c.is_ascii_alphabetic())
        && name
            .chars()
            .all(|c| c.is_ascii_alphanumeric() || matches!(c, ' ' | '\'' | '-' | '.'))
}

/// **The Registry's name check**: trimmed and collapsed, the shape rule
/// ([`BAD_NAME`]), and not equal (ASCII case-insensitive) to any programme
/// hull's current name or any row's mark ([`NAME_TAKEN`]).
///
/// # Errors
///
/// [`BAD_NAME`] or [`NAME_TAKEN`].
pub fn check_hull_name(
    w: &World,
    port: &ProgrammePort<'_>,
    raw: &str,
) -> Result<String, &'static str> {
    let name = normalize_name(raw);
    if !name_shape_ok(&name) {
        return Err(BAD_NAME);
    }
    let taken = programme_rows(w, port).any(|row| {
        row.mark.eq_ignore_ascii_case(&name)
            || name_of(w, ObjId(row.hull)).eq_ignore_ascii_case(&name)
    });
    if taken {
        return Err(NAME_TAKEN);
    }
    Ok(name)
}

// ---- the verbs ----------------------------------------------------------------

/// The credit instrument.
fn credit() -> Option<InstrumentId> {
    InstrumentId::new(CREDIT)
}

/// An amount in minor units through the economy's one render (`25000.00cr`).
pub(crate) fn money_minor(ctx: &Ctx<'_>, minor: i64) -> String {
    match credit() {
        Some(instrument) => mush_economy::money(ctx, &instrument, Amount::from_minor(minor)),
        None => format!("{minor}"),
    }
}

/// An amount in major units at the credit's scale.
fn money_major(ctx: &Ctx<'_>, major: u64) -> String {
    match minor_of(major, credit_scale(ctx.w)) {
        Some(minor) => money_minor(ctx, minor),
        None => format!("{major}cr"),
    }
}

/// Say one line to the actor under the `tacsim` tag.
pub(crate) fn say(ctx: &mut Ctx<'_>, line: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "tacsim", line.into());
}

/// The office room and its name, and the port's name. A port that is not laid up has no room yet.
pub(crate) fn office_of(w: &World, port: &ProgrammePort<'_>) -> (Option<ObjId>, String, String) {
    let office = room_key(&port.def.area, &port.programme.office)
        .ok()
        .and_then(|key| room_by_key(w, &key));
    let office_name = office.map_or_else(|| "Co-op office".to_owned(), |room| name_of(w, room));
    (office, office_name, port_name(port.def))
}

/// The actor's own enrolment, as the store holds it.
pub(crate) fn own_enrolment(w: &World, actor: ObjId) -> Option<Enrolment> {
    w.module_state::<TacsimStore>()?
        .enrolment_of(actor)
        .cloned()
}

/// What the Co-op's books hold for the asker, read by gateway account.
pub(crate) enum Books<'a> {
    /// No enrolment for the account (or the character, when the account does
    /// not resolve).
    Absent,
    /// The account's enrolment — perhaps another character's (an alt).
    Present(&'a Enrolment),
    /// The account's document is held unreadable.
    Unreadable,
}

/// **The asker's books, by gateway account** (D-18-25, L5: one enrolment per
/// account, so the document is the account's, not the character's). An
/// unresolved account falls back to `own` — the character's own enrolment —
/// as does an account with no document of its own.
pub(crate) fn account_books<'a>(
    w: &'a World,
    actor: ObjId,
    own: Option<&'a Enrolment>,
) -> Books<'a> {
    let state = w
        .module_state::<mush_sim::AccountOracle>()
        .and_then(|oracle| oracle.account_of(actor))
        .and_then(|account| {
            w.module_state::<TacsimStore>()
                .map(|store| match store.enrolment_state(account) {
                    EnrolmentState::Present(e) => Books::Present(e),
                    EnrolmentState::Unreadable => Books::Unreadable,
                    EnrolmentState::Absent => Books::Absent,
                })
        });
    match (state, own) {
        (Some(Books::Present(e)), _) => Books::Present(e),
        (Some(Books::Unreadable), _) => Books::Unreadable,
        (Some(Books::Absent) | None, Some(e)) => Books::Present(e),
        (Some(Books::Absent) | None, None) => Books::Absent,
    }
}

/// The row of `hull` among the [`programme_rows`] (the map's and the register's).
fn row_of<'a>(w: &'a World, port: &ProgrammePort<'a>, hull: ObjId) -> Option<&'a HullRow> {
    let on_map = port.map.hulls.iter().find(|row| row.hull == hull.0);
    on_map.or_else(|| {
        crate::port::owned::owned(w, hull)
            .filter(|owned| owned.design == port.programme.unit)?
            .ship()
    })
}

/// **Every hull row of the programme** (doc 38a/b F-06, the one reader): the port map's rows,
/// then the Trust's built hulls of the programme's unit — register rows
/// (`crate::port::owned`) the house ferry brought home (doc 39 cut IN.10). A built hull is never
/// a programme row, so every reader that names the programme's hulls reads this, not the map.
pub(crate) fn programme_rows<'a>(
    w: &'a World,
    port: &ProgrammePort<'a>,
) -> impl Iterator<Item = &'a HullRow> {
    let unit = port.programme.unit.as_str();
    port.map.hulls.iter().chain(
        crate::port::owned::rows(w)
            .filter(move |owned| owned.design.as_str() == unit)
            .filter_map(crate::port::owned::OwnedHull::ship),
    )
}

/// **`+coop`, `+coop/enrol`, `+coop/statement`** (doc 18 §4.1), and cut IC13's
/// `+coop/buyout` and `+coop/release`.
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line said to the actor.
pub(crate) fn coop_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_open(ctx)?;
    if ctx.switches.has("enroll") {
        enrol(ctx)
    } else if ctx.switches.has("statement") {
        statement(ctx)
    } else if ctx.switches.has("buyout") {
        crate::port::buyout::buyout_cmd(ctx)
    } else if ctx.switches.has("release") {
        crate::port::recall::release_cmd(ctx)
    } else if ctx.switches.has("refit") {
        // Doc 20 cut SM.3a: the Co-op's yard.
        crate::port::refit::refit_cmd(ctx)
    } else {
        terms(ctx)
    }
}

/// The command and interface share the same availability boundary.
fn require_open(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    let enabled = ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(TacsimStore::enabled);
    if !enabled {
        return Err(CmdError::msg(NOT_ENABLED));
    }
    if programme_port(ctx.w).is_none() {
        return Err(CmdError::msg(NOT_OPEN_HERE));
    }
    Ok(())
}

/// `+coop`: the registrar's line, the terms, the free hulls and the charter
/// line, the live lease first (D-18-23; L21).
fn terms(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    for line in terms_lines(ctx)? {
        say(ctx, line);
    }
    Ok(())
}

/// Read the asker's programme terms without emitting output or changing state.
pub(crate) fn terms_lines(ctx: &Ctx<'_>) -> Result<Vec<String>, CmdError> {
    require_open(ctx)?;
    let actor = ctx.actor;
    let (lines, warn_lease, books_dark) = {
        let Some(port) = programme_port(ctx.w) else {
            return Err(CmdError::msg(NOT_OPEN_HERE));
        };
        let programme = port.programme;
        let share = signing_share_permille(ctx.w, programme.share_permille);
        let stake = money_major(ctx, programme.stake_major);
        let buyout = money_major(ctx, programme.buyout_major);
        let new_dray = money_major(ctx, NEW_DRAY_MAJOR);
        let free = free_hulls(ctx.w, &port).len();
        let mut lines = vec![
            format!("The registrar says, \"{}\"", registrar_line(share)),
            format!(
                "Terms: a {stake} stake; {share}‰ of trading margin over the Co-op's reference \
                 prices; buyout {buyout}, fixed at signing (a new Dray from the Yard is \
                 {new_dray}); {TERMS_ONE_AT_A_TIME}",
            ),
            format!("Drays free: {free} of {}.", programme.pool),
        ];
        let enrolment = own_enrolment(ctx.w, actor);
        let mut warn_lease = None;
        let mut books_dark = false;
        let charter_line = match live_charter(ctx.w, actor) {
            Some(charter) => match enrolment.as_ref().filter(|e| e.lease == charter.contract.0) {
                Some(e) => format!(
                    "Your charter: the {} ({}); buyout {}. +coop/statement reads your lay.",
                    e.name,
                    e.mark,
                    money_minor(ctx, e.buyout_minor)
                ),
                None => {
                    warn_lease = Some(charter.contract.0);
                    let mark = row_of(ctx.w, &port, charter.hull)
                        .map_or_else(String::new, |r| r.mark.clone());
                    CHARTER_BOOKS_DARK
                        .replace("{name}", &name_of(ctx.w, charter.hull))
                        .replace("{mark}", &mark)
                }
            },
            // No live charter: the books are the gateway account's (L5), so an
            // alt on an enrolled account, or a pilot whose lease is disputed, is
            // never invited to an enrolment the desk would refuse.
            None => match account_books(ctx.w, actor, enrolment.as_ref()) {
                Books::Present(e) if e.pilot != actor => ENROLLED_ONCE.to_owned(),
                // Cut IC13: a graduate, and a buyout being entered.
                Books::Present(e) if e.status == EnrolmentStatus::Graduated => {
                    if titled_to(ctx.w, e.hull, &PrincipalId::Object(actor)) {
                        GRADUATED_LINE
                            .replace("{name}", &e.name)
                            .replace("{mark}", &e.mark)
                    } else {
                        format!(
                            "Your charter of the {} ({}) was bought out; the Co-op's lay has ended.",
                            e.name, e.mark
                        )
                    }
                }
                Books::Present(e) if e.status == EnrolmentStatus::BuyoutPending => {
                    BUYOUT_PENDING_LINE
                        .replace("{name}", &e.name)
                        .replace("{mark}", &e.mark)
                }
                Books::Present(e) if e.status == EnrolmentStatus::Revoked => {
                    let ended = format!("Your charter of the {} ({}) has ended.", e.name, e.mark);
                    // The owner's 2026-11-17 ruling: the way back, unless staff revoked it.
                    match recharter_hint(ctx.w) {
                        Some(hint) if may_recharter(ctx.w, e).is_ok() => format!("{ended} {hint}"),
                        _ => ended,
                    }
                }
                Books::Present(e) => CHARTER_NOT_IN_FORCE
                    .replace("{name}", &e.name)
                    .replace("{mark}", &e.mark),
                Books::Unreadable => {
                    books_dark = true;
                    BOOKS_UNREADABLE.to_owned()
                }
                Books::Absent => {
                    let (_, office, port_name) = office_of(ctx.w, &port);
                    format!(
                        "Enroll at the {office} in {port_name}: +coop/enroll <a name for your ship>."
                    )
                }
            },
        };
        lines.push(charter_line);
        (lines, warn_lease, books_dark)
    };
    if let Some(lease) = warn_lease {
        tracing::warn!(lease, "tacsim: a live charter has no readable enrollment");
    }
    if books_dark {
        tracing::error!(
            "tacsim: +coop found an unreadable enrollment for the asker's account; staff repair the \
             tacsim:coop: document"
        );
    }
    Ok(lines)
}

/// `+coop/statement`: the frozen terms, the counters and the cash.
fn statement(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    for line in statement_lines(ctx)? {
        say(ctx, line);
    }
    Ok(())
}

/// Read the asker's frozen terms, counters and available cash.
pub(crate) fn statement_lines(ctx: &Ctx<'_>) -> Result<Vec<String>, CmdError> {
    require_open(ctx)?;
    let actor = ctx.actor;
    let Some(e) = own_enrolment(ctx.w, actor) else {
        if let Some(charter) = live_charter(ctx.w, actor) {
            tracing::warn!(
                lease = charter.contract.0,
                "tacsim: +coop/statement found a live charter with no readable enrollment"
            );
            return Err(CmdError::msg(BOOKS_UNREADABLE));
        }
        return Err(CmdError::msg(NO_CHARTER));
    };
    let stake = money_minor(ctx, e.stake_minor);
    let buyout = money_minor(ctx, e.buyout_minor);
    let margin = money_minor(ctx, e.margin_minor);
    let shares = money_minor(ctx, e.shares_minor);
    let cash = match crate::port::credit::own_account(ctx.w, actor).and_then(Account::available) {
        Some(available) => format!(
            "  Cash: {} available; the buyout is {buyout}.",
            money_minor(ctx, available.minor())
        ),
        None => format!("  Cash: no account is open; the buyout is {buyout}."),
    };
    // The lease is the authority on "in force" (D-18-23, L8), never the
    // document: a disputed lease, or one whose end the observer has not folded,
    // is not in force whatever the enrolment's status says.
    let in_force = live_charter(ctx.w, actor).is_some_and(|c| c.contract.0 == e.lease);
    let charter = if in_force {
        "Charter: in force."
    } else if e.status == EnrolmentStatus::Graduated {
        if titled_to(ctx.w, e.hull, &PrincipalId::Object(actor)) {
            "Charter: bought out; the hull is yours."
        } else {
            "Charter: bought out."
        }
    } else if e.status == EnrolmentStatus::BuyoutPending {
        "Charter: buyout being entered."
    } else if e.status == EnrolmentStatus::Revoked {
        "Charter: ended."
    } else {
        "Charter: not in force."
    };
    Ok(vec![
        format!(
            "Statement: the {} ({}), First Captain program.",
            e.name, e.mark
        ),
        format!(
            "  Terms: stake {stake}; {}‰ of trading margin; buyout {buyout}.",
            e.share_permille
        ),
        format!(
            "  Sales: {}; margin {margin}; Co-op share paid {shares}.",
            e.sales
        ),
        cash,
        format!("  {charter}"),
    ])
}

/// Everything `+coop/enrol` resolved before its first write (step 9).
struct EnrolPlan {
    /// **A re-charter** (the owner's 2026-11-17 ruling): the account's last charter ended by
    /// dormancy, release or a lease ended elsewhere, and its hull is back in the pool. The
    /// stake is not paid again, and `stake_minor` is the first charter's.
    recharter: bool,
    account: mush_core::AccountId,
    trust: PrincipalId,
    trust_scope: OrgScopeId,
    trust_account: AccountId,
    instrument: InstrumentId,
    hull: ObjId,
    hull_owner: ObjId,
    mark: String,
    laid_up_name: String,
    stowage: ObjId,
    /// Cut IC13 (reviewer F1): the Trust's Active vault already on the stowage (a
    /// recalled hull's re-homed hold), proved in step 9 and re-owned after the post;
    /// `None` creates one.
    existing: Option<mush_economy::VaultId>,
    gallery_name: String,
    name: String,
    stake_minor: i64,
    buyout_minor: i64,
    share_permille: u32,
    programme: CanonicalId,
    pack: CanonicalId,
    entry: CanonicalId,
}

/// **Whether the account's last charter lets it charter again** (the owner's 2026-11-17
/// ruling, amending D-18-25's one enrolment for ever): `Ok` with the first charter's stake when the
/// charter ended by dormancy, by `+coop/release` or by a lease ended outside the programme's
/// verbs, its lease is over and its hold vault is no longer the pilot's (the recall's return
/// half has run, so the account never holds two hulls). A live, pending or graduated charter, a
/// staff revocation, and a hull not back yet each refuse with their own line.
fn may_recharter(w: &World, e: &Enrolment) -> Result<i64, String> {
    let named = |line: &str| line.replace("{name}", &e.name).replace("{mark}", &e.mark);
    match (&e.status, &e.ended) {
        (EnrolmentStatus::Graduated, _) => return Err(GRADUATED_ONCE.to_owned()),
        (EnrolmentStatus::Revoked, Some(EndCause::Revoked { .. })) => {
            return Err(named(REVOKED_FINAL));
        }
        (
            EnrolmentStatus::Revoked,
            Some(EndCause::Dormant | EndCause::Released | EndCause::LeaseEnded),
        ) => {}
        _ => return Err(ENROLLED_ONCE.to_owned()),
    }
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return Err(FAILED.to_owned());
    };
    let snapshot = economy.snapshot();
    let lease_over = snapshot
        .contract(ContractId(e.lease))
        .is_none_or(|c| c.state.is_terminal());
    let hold_back = snapshot
        .vault(mush_economy::VaultId(e.vault))
        .is_none_or(|v| v.owner != PrincipalId::Object(e.pilot));
    if !(lease_over && hold_back) {
        return Err(named(RECHARTER_WAIT));
    }
    Ok(e.stake_minor)
}

/// [`RECHARTER_HINT`] filled with the programme's desk and port; `None` off the programme.
#[must_use]
pub fn recharter_hint(w: &World) -> Option<String> {
    let port = programme_port(w)?;
    let (_, office, port_name) = office_of(w, &port);
    Some(
        RECHARTER_HINT
            .replace("{office}", &office)
            .replace("{port}", &port_name),
    )
}

/// **What a captain who signs now gets and owes**, in minor units: what the desk quotes, and what
/// [`plan_enrolment`] freezes on the papers.
pub(crate) struct Offer {
    /// The working cash that the Trust pays a new captain, once.
    pub(crate) stake_minor: i64,
    /// What the Trust keeps above every stake.
    floor_minor: i64,
    /// The price of the hull.
    pub(crate) buyout_minor: i64,
    /// The Co-op's share of trading margin.
    pub(crate) share_permille: u32,
}

/// The [`Offer`] of `programme`. `None` when its amounts overflow the credit's scale.
pub(crate) fn offer_of(w: &World, programme: &ProgrammeDef) -> Option<Offer> {
    let scale = credit_scale(w);
    Some(Offer {
        stake_minor: minor_of(programme.stake_major, scale)?,
        floor_minor: minor_of(programme.floor_major, scale)?,
        buyout_minor: minor_of(programme.buyout_major, scale)?,
        share_permille: signing_share_permille(w, programme.share_permille),
    })
}

/// **What `+coop/enroll` would answer `actor` for a name that is free and well formed.**
///
/// # Errors
///
/// The refusal.
pub(crate) fn enrol_answer(ctx: &impl Reads, actor: ObjId) -> Result<(), String> {
    if let Some(line) = crate::surface::retrieval::desk_line(ctx.world(), actor) {
        return Err(line);
    }
    plan_enrolment(ctx, actor, None).map(drop)
}

/// Steps 1–9: every check and every resolution, read-only. `Err` carries the
/// refusal text. Without a name `typed` the checks are those that no name can pass, and the ship is
/// called by her class.
#[allow(clippy::too_many_lines)]
fn plan_enrolment(
    ctx: &impl Reads,
    actor: ObjId,
    typed: Option<&str>,
) -> Result<EnrolPlan, String> {
    let w = ctx.world();
    let Some(port) = programme_port(w) else {
        return Err(NOT_OPEN_HERE.to_owned());
    };
    // 1. The name is given.
    if typed == Some("") {
        return Err(NAME_USAGE.to_owned());
    }
    // 2. At the office.
    let (office, office_name, port_name) = office_of(w, &port);
    let here = w.get(actor).and_then(|o| o.location);
    if office.is_none() || here != office {
        return Err(format!(
            "Enrollment is signed at the {office_name} in {port_name}."
        ));
    }
    // 3. The gateway account (fail closed).
    let Some(account) = w
        .module_state::<mush_sim::AccountOracle>()
        .and_then(|oracle| oracle.account_of(actor))
    else {
        return Err(NO_ACCOUNT_MATCH.to_owned());
    };
    // 4. One charter at a time (D-18-25, L5, as amended); the live lease is a second guard.
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Err(NOT_ENABLED.to_owned());
    };
    let first_stake = match store.enrolment_state(account) {
        // The owner's 2026-11-17 ruling: a recalled pilot may charter again.
        EnrolmentState::Present(e) => Some(may_recharter(w, e)?),
        EnrolmentState::Unreadable => {
            tracing::error!(
                "tacsim: +coop/enroll found an unreadable enrollment for the enrolling account; \
                 staff repair the tacsim:coop: document"
            );
            return Err(BOOKS_UNREADABLE.to_owned());
        }
        EnrolmentState::Absent => None,
    };
    if live_charter(w, actor).is_some() {
        return Err(ENROLLED_ONCE.to_owned());
    }
    // 5. The readiness gate (L1).
    let report = desk_readiness(ctx);
    if let Err(line) = enrol_gate(&report) {
        tracing::info!(line = %line.text, "tacsim: +coop/enroll is closed by the readiness gate");
        return Err(NOT_OPEN.to_owned());
    }
    // 6. The name.
    let name = match typed {
        Some(raw) => check_hull_name(w, &port, raw).map_err(str::to_owned)?,
        None => HULL_CLASS.to_owned(),
    };
    // 7. The hull.
    let Some(row) = free_hulls(w, &port).first().copied() else {
        return Err(no_hull(w, &port));
    };
    // 8. The capital (`pool_can_fund`'s shape).
    let programme = port.programme;
    let Some(offer) = offer_of(w, programme) else {
        tracing::error!("tacsim: +coop/enroll: the program's amounts overflow the credit scale");
        return Err(FAILED.to_owned());
    };
    // A re-charter pays no stake, so it needs none of the programme's capital.
    let (stake_minor, staked_now) = match first_stake {
        Some(first) => (first, 0),
        None => (offer.stake_minor, offer.stake_minor),
    };
    let Some(economy) = w.module_state::<EconomyStore>() else {
        tracing::error!("tacsim: +coop/enroll: the economy is not composed");
        return Err(FAILED.to_owned());
    };
    let Some(trust_account) = port.trust_account() else {
        tracing::error!("tacsim: +coop/enroll: the Trust has no program account");
        return Err(FAILED.to_owned());
    };
    let funded = economy
        .snapshot()
        .account(trust_account)
        .and_then(Account::available)
        .and_then(|available| available.minor().checked_sub(staked_now))
        .is_some_and(|left| left >= offer.floor_minor);
    if !funded {
        return Err(NO_CAPITAL.to_owned());
    }
    // 9. Resolve, still read-only.
    let failed = |what: &str| {
        tracing::error!(what, "tacsim: +coop/enroll could not resolve a step");
        FAILED.to_owned()
    };
    // A frozen economy refuses the offer (`offer_lease`'s first check), but
    // step 10a would already have opened the pilot's account by then — and the
    // command's refusal discards that write while RAM keeps the account. So the
    // freeze is read here, before the first write, and nothing is written.
    if economy.is_frozen() {
        tracing::warn!("tacsim: +coop/enroll refused: the economy is frozen");
        return Err(FAILED.to_owned());
    }
    let trust = port.trust().ok_or_else(|| failed("the Trust"))?;
    let trust_scope = port
        .trust_scope()
        .ok_or_else(|| failed("the Trust's scope"))?;
    let instrument = credit().ok_or_else(|| failed("the credit instrument"))?;
    let (interior, _) = crate::port::hull::hull_spec(store, programme)
        .ok_or_else(|| failed("the hull template"))?;
    crate::port::hull::berths_slot(programme, interior).map_err(|_| failed("the berths slot"))?;
    row.rooms
        .get(&interior.space)
        .ok_or_else(|| failed("the airlock"))?;
    let stowage = row
        .rooms
        .get(&interior.store)
        .map(|obj| ObjId(*obj))
        .ok_or_else(|| failed("the stowage"))?;
    let backing = CustodyRef::SpatialInterior(stowage);
    if mush_sim::InteriorCustodyProvider.backing_valid(w, &backing) != Some(true) {
        return Err(failed("the stowage backing"));
    }
    // Cut IC13 (reviewer F1; IC6 L6 holds): a vault already on the stowage is proved
    // here, before any write — it must be the Trust's own Active vault on exactly this
    // backing (a recalled hull's hold, L5) — and re-owned in 10f, after the post.
    let existing = match economy.snapshot().vault_by_backing(&backing) {
        None => None,
        Some(v) if v.owner == trust && v.status == VaultStatus::Active && v.backing == backing => {
            Some(v.id)
        }
        Some(v) => {
            tracing::error!(
                vault = v.id.0,
                owner = ?v.owner,
                "tacsim: +coop/enroll: the stowage holds a vault that is not the Trust's own"
            );
            return Err(failed("the stowage vault"));
        }
    };
    let hull = ObjId(row.hull);
    let hull_owner = w
        .get(hull)
        .map(|o| o.owner)
        .ok_or_else(|| failed("the hull"))?;
    let gallery_name = port
        .map
        .presentation
        .map(|g| name_of(w, ObjId(g)))
        .ok_or_else(|| failed("the gallery"))?;
    let plan = EnrolPlan {
        recharter: first_stake.is_some(),
        account,
        trust,
        trust_scope,
        trust_account,
        instrument,
        hull,
        hull_owner,
        mark: row.mark.clone(),
        // Doc 18 cut IC8 (lead 2d; lead ruling L18): a historical label, not an
        // identity, bounded here so a staff rename past the document's bound can
        // never strand the lowest free hull.
        laid_up_name: clamp_label(name_of(w, hull)),
        stowage,
        existing,
        gallery_name,
        name,
        stake_minor,
        buyout_minor: offer.buyout_minor,
        share_permille: offer.share_permille,
        programme: programme.id.clone(),
        pack: port.pack.clone(),
        entry: port.entry.clone(),
    };
    // Doc 18 cut IC8 (lead 2d): the document's own invariants, checked on every
    // field the plan already knows, before the first write.
    if let Err(error) = enrolment_of(&plan, actor, 0, 0, 0, w.now()).check() {
        tracing::error!(%error, "tacsim: +coop/enroll: the enrollment would not check");
        return Err(FAILED.to_owned());
    }
    Ok(plan)
}

/// A label cut to [`MAX_ENROLMENT_TEXT_BYTES`] on a char boundary (doc 18 cut IC8).
fn clamp_label(mut text: String) -> String {
    if text.len() > MAX_ENROLMENT_TEXT_BYTES {
        let mut cut = MAX_ENROLMENT_TEXT_BYTES;
        while cut > 0 && !text.is_char_boundary(cut) {
            cut = cut.saturating_sub(1);
        }
        text.truncate(cut);
    }
    text
}

/// The enrolment document a plan writes, with the ids the writes mint.
fn enrolment_of(
    plan: &EnrolPlan,
    pilot: ObjId,
    lease: u64,
    vault: u64,
    credit_account: u64,
    enrolled_at: i64,
) -> Enrolment {
    Enrolment {
        schema: ENROLMENT_SCHEMA,
        account: plan.account,
        pilot,
        programme: plan.programme.clone(),
        pack: plan.pack.clone(),
        entry: plan.entry.clone(),
        hull: plan.hull,
        mark: plan.mark.clone(),
        laid_up_name: plan.laid_up_name.clone(),
        name: plan.name.clone(),
        lease,
        vault,
        credit_account,
        stake_minor: plan.stake_minor,
        share_permille: plan.share_permille,
        buyout_minor: plan.buyout_minor,
        enrolled_at,
        status: EnrolmentStatus::Active,
        leased_at: enrolled_at,
        buyout: None,
        ended_at: None,
        ended: None,
        sales: 0,
        margin_minor: 0,
        shares_minor: 0,
    }
}

/// **A refusal after the first write** (L6, L16). Dispatch rolls back only the
/// deferred queue when a handler returns `Err`, never RAM, so a refusal past
/// step 10a would discard the opened account's, the offered lease's and the
/// unwind's documents while RAM kept all three — an account and a cancelled
/// lease the store never received, gone at the next reboot with their ids
/// handed out again. Pinning the queue (the move `mush_economy::post` and
/// `mush_canon::commit` make for the same reason) keeps the residue L16 names
/// the same in RAM and on disk.
fn failed_after_writes(ctx: &mut Ctx<'_>) -> CmdError {
    ctx.out.pin_deferred();
    CmdError::msg(FAILED)
}

/// End a lease this enrolment offered (a refusal after the offer, L6).
fn unwind_lease(ctx: &mut Ctx<'_>, lease: ContractId, plan: &EnrolPlan) {
    let key = LeaseKey {
        lessor: plan.trust.clone(),
        premises: plan.hull,
    };
    match mush_economy::end_lease(ctx, lease, &key) {
        Ok(outcome) => {
            tracing::error!(
                lease = lease.0,
                ?outcome,
                "tacsim: +coop/enroll ended its own lease"
            );
        }
        Err(error) => {
            tracing::error!(lease = lease.0, %error, "tacsim: +coop/enroll could not end its own lease");
        }
    }
}

/// **`+coop/enrol <name>`** — ONE command, ONE batch (doc 18 §4.1; L6).
#[allow(clippy::too_many_lines)]
fn enrol(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // Doc 41 cut RS.5 (Q-41-13): the desk refuses a delinquent debtor and reinstates the debt
    // (its line on the reinstatement's commit).
    if crate::surface::retrieval::refused_at_desk(ctx) {
        return Ok(());
    }
    let plan =
        plan_enrolment(ctx, ctx.actor, Some(ctx.args.raw().trim())).map_err(CmdError::msg)?;
    let actor = ctx.actor;
    // 10a. The pilot's account, when absent (D-18-6).
    let existing = crate::port::credit::own_account(ctx.w, actor).map(|a| a.id);
    let (pilot_account, opened) = match existing {
        Some(id) => (id, false),
        None => {
            let Some(id) = ctx
                .w
                .module_state_mut::<EconomyStore>()
                .and_then(EconomyStore::alloc_account)
            else {
                tracing::error!("tacsim: +coop/enroll: the account allocator is spent");
                return Err(CmdError::msg(FAILED));
            };
            let name = SmolStr::new(name_of(ctx.w, actor));
            mush_economy::open_account(
                ctx,
                Account {
                    id,
                    owner: PrincipalId::Object(actor),
                    instrument: plan.instrument.clone(),
                    scope: None,
                    name,
                    status: AccountStatus::Active,
                    posted_balance: Amount::ZERO,
                    held_amount: Amount::ZERO,
                    last_hold_seq: 0,
                    credit: CreditPolicy::forbid(),
                    last_journal_seq: 0,
                    revision: 1,
                    approval: None,
                },
            );
            (id, true)
        }
    };
    // 10b. The vault id (nothing persisted until 10f): a recalled hull's re-homed
    // hold keeps its id (cut IC13); otherwise one is allocated.
    let vault_id = match plan.existing {
        Some(id) => id,
        None => {
            let Some(id) = ctx
                .w
                .module_state_mut::<EconomyStore>()
                .and_then(EconomyStore::alloc_vault)
            else {
                tracing::error!("tacsim: +coop/enroll: the vault allocator is spent");
                return Err(failed_after_writes(ctx));
            };
            id
        }
    };
    // 10c. The lease (D-18-21; L3: 1 minor on the Manual clock, never due).
    let lease = match mush_economy::offer_lease(
        ctx,
        LeaseSpec {
            name: SmolStr::new(format!("First Captain charter, {}", plan.mark)),
            lessor: plan.trust.clone(),
            scope: Some(plan.trust_scope),
            tenants: vec![PrincipalId::Object(actor)],
            premises: plan.hull,
            rent: ObligationTemplate {
                debtor: PrincipalId::Object(actor),
                creditor: plan.trust.clone(),
                debit_account: pilot_account,
                credit_account: plan.trust_account,
                amount: Amount::from_minor(1),
                schedule: EconomicSchedule::new(EconomicClock::Manual, i64::MAX, None, 1),
                grace: GracePolicy::default(),
                notify_on_success: false,
            },
        },
    ) {
        Ok(lease) => lease,
        Err(error) => {
            tracing::error!(%error, "tacsim: +coop/enroll: the lease was not offered");
            return Err(failed_after_writes(ctx));
        }
    };
    // 10d. The pilot accepts, as themselves; the lease must be Active.
    let accepted = matches!(
        mush_economy::accept_contract(ctx, lease),
        Ok(mush_economy::AcceptOutcome::Accepted { .. })
    );
    let active = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().contract(lease).map(|c| c.state))
        == Some(ContractState::Active);
    if !(accepted && active) {
        tracing::error!(
            lease = lease.0,
            "tacsim: +coop/enroll: the lease did not come into force"
        );
        unwind_lease(ctx, lease, &plan);
        return Err(failed_after_writes(ctx));
    }
    // 10e. The stake — the post is the last fallible step. A re-charter pays none (the
    // owner's 2026-11-17 ruling: the stake is paid only once).
    if !plan.recharter {
        post_stake(ctx, lease, &plan, actor, pilot_account)?;
    }
    // ---- past the post nothing is fallible (L6) ----
    finish_enrol(ctx, &plan, actor, lease, vault_id, pilot_account, opened)
}

/// Step 10e, the stake's post: `Err` after the lease is unwound.
fn post_stake(
    ctx: &mut Ctx<'_>,
    lease: ContractId,
    plan: &EnrolPlan,
    actor: ObjId,
    pilot_account: AccountId,
) -> Result<(), CmdError> {
    let (Some(debit), credit_amount) = (
        Amount::from_minor(plan.stake_minor).checked_neg(),
        Amount::from_minor(plan.stake_minor),
    ) else {
        unwind_lease(ctx, lease, plan);
        return Err(failed_after_writes(ctx));
    };
    let stake_plan = EconomyPlan {
        description: format!("First Captain stake for #{}", actor.0),
        ..EconomyPlan::new(
            stake_key(lease),
            plan.trust.clone(),
            EconomicCause::Internal {
                kind: SmolStr::new_static(STAKE_KEY_NAMESPACE),
                id: lease.0,
            },
            vec![
                RequestedLine {
                    account: plan.trust_account,
                    delta: debit,
                    memo: SmolStr::new_static(STAKE_KEY_NAMESPACE),
                },
                RequestedLine {
                    account: pilot_account,
                    delta: credit_amount,
                    memo: SmolStr::new_static(STAKE_KEY_NAMESPACE),
                },
            ],
        )
    };
    match mush_economy::post(ctx, &stake_plan) {
        Ok(PostOutcome::Posted(_) | PostOutcome::AlreadyPosted(_)) => Ok(()),
        other => {
            tracing::error!(lease = lease.0, outcome = ?other, "tacsim: +coop/enroll: the stake did not post");
            unwind_lease(ctx, lease, plan);
            Err(failed_after_writes(ctx))
        }
    }
}

/// Steps 10f–11, past the post, where nothing is fallible (L6): the hold vault, the hull's
/// name, the enrolment document and the reply. `Err` only when the final document does not
/// check (doc 18 cut IC8), after the writes.
fn finish_enrol(
    ctx: &mut Ctx<'_>,
    plan: &EnrolPlan,
    actor: ObjId,
    lease: ContractId,
    vault_id: mush_economy::VaultId,
    pilot_account: AccountId,
    opened: bool,
) -> Result<(), CmdError> {
    // 10f. The hold vault on the hull's stowage (backing proved in step 9). Cut
    // IC13: a recalled hull's re-homed hold is re-owned to the pilot instead, with
    // the fuel and stores the last captain left in it (owner item O1).
    let hold_name = SmolStr::new(format!("{} hold", plan.mark));
    match plan.existing {
        None => mush_economy::create_vault(
            ctx,
            Vault {
                id: vault_id,
                owner: PrincipalId::Object(actor),
                scope: None,
                name: hold_name,
                backing: CustodyRef::SpatialInterior(plan.stowage),
                status: VaultStatus::Active,
                revision: 1,
            },
        ),
        Some(id) => {
            // Step 9 proved the vault exists and the owner is no System principal, so
            // this cannot answer `false`; past the post nothing is fallible (L6), so
            // a breach is logged and the enrolment stands.
            if !mush_economy::rehome_vault(ctx, id, PrincipalId::Object(actor), None, hold_name) {
                tracing::error!(
                    vault = id.0,
                    hull = plan.hull.0,
                    pilot = actor.0,
                    "tacsim: +coop/enroll: invariant breach: the re-homed hold vault was not \
                     re-owned; the enrollment stands; re-own the hold vault by hand"
                );
            }
        }
    }
    // 10g. The hull takes the pilot's name; the mark (its alias) stays. The
    // description is written under the hull's own owner, never the pilot's
    // (D-18-22).
    if let Err(error) = ctx.w.set_name(plan.hull, &plan.name) {
        tracing::error!(hull = plan.hull.0, %error, "tacsim: +coop/enroll could not rename the hull");
    }
    if ctx.w.attr(plan.hull, "desc").is_none() {
        let desc = HULL_DESC_TEMPLATE.replace("{mark}", &plan.mark);
        if let Err(error) = ctx
            .w
            .set_attr(plan.hull, "desc", Attr::text(desc, plan.hull_owner))
        {
            tracing::error!(hull = plan.hull.0, %error, "tacsim: +coop/enroll could not describe the hull");
        }
    }
    // 10h. The enrolment document, checked again on its final value (doc 18 cut
    // IC8, lead 2d): past the writes a failure is `failed_after_writes`, logged.
    let enrolment = enrolment_of(
        plan,
        actor,
        lease.0,
        vault_id.0,
        pilot_account.0,
        ctx.w.now(),
    );
    if let Err(error) = enrolment.check() {
        tracing::error!(lease = lease.0, %error, "tacsim: +coop/enroll: the enrollment did not check");
        return Err(failed_after_writes(ctx));
    }
    put_enrolment(ctx, &enrolment);
    // 11. The reply (doc 18 §2 step 4).
    if opened {
        say(
            ctx,
            format!(
                "{ACCOUNT_OPENER} opens account #{} in your name.",
                pilot_account.0
            ),
        );
    }
    say(
        ctx,
        format!(
            "The Co-op charters you {}, laid up as the {}, now the {}, cradled at the {}.",
            plan.mark, plan.laid_up_name, plan.name, plan.gallery_name
        ),
    );
    let buyout = money_minor(ctx, plan.buyout_minor);
    if plan.recharter {
        say(
            ctx,
            RECHARTERED_TERMS
                .replace("{buyout}", &buyout)
                .replace("{countersign}", COUNTERSIGN),
        );
        return Ok(());
    }
    let stake = money_minor(ctx, plan.stake_minor);
    say(
        ctx,
        format!("{stake} staked to you. Buyout {buyout}. {COUNTERSIGN} countersigns."),
    );
    Ok(())
}

// ---- the observer ---------------------------------------------------------------

/// **A staff-ended charter is seen** (doc 18 §4.1; lead ruling L17): on a
/// contract reaching `Settled`, `Cancelled` or `Expired`, the `Active`
/// enrolment for that lease is written back `Revoked` (cause `LeaseEnded`) and
/// its pilot told.
///
/// **Cut IC13 (lead ruling L7)**: a `BuyoutPending` enrolment whose lease or whose
/// buyout contract reaches a terminal state goes to
/// `crate::port::buyout::settle_buyout`, which reads both contracts from the
/// economy (never the event alone) and graduates, re-charters, or waits.
/// `Graduated` and `Revoked` enrolments, `Disputed` and every non-terminal state:
/// nothing. Never panics, no `?`; a no-op on a roster without the TacSim layer.
///
/// **Doc 53 unit CL.8**: [`helm_of`] reads the leases and the titles, so when one of them changes
/// the people aboard get the `space.cockpit` frame that names their station, and so do those aboard
/// the ship that the holder commands in its place.
#[derive(Debug, Default)]
pub struct CoopObserver;

impl EconomyObserver for CoopObserver {
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, ev: &EconomicEvent) {
        // Composition places the market observer first: its owner settlement
        // stamp exists before the optional lesson retains a permanent copy.
        crate::quest::evidence::on_economic_event(ctx, ev);
        match ev {
            EconomicEvent::ContractChanged { id, state, .. } => {
                let charter = ctx.w.module_state::<TacsimStore>().and_then(|store| {
                    store
                        .enrolment_for_lease(id.0)
                        .or_else(|| store.enrolment_for_buyout(id.0))
                        .map(|e| (e.hull, e.pilot))
                });
                match state {
                    ContractStateKind::Settled
                    | ContractStateKind::Cancelled
                    | ContractStateKind::Expired => on_terminal(ctx, *id),
                    ContractStateKind::Draft
                    | ContractStateKind::Offered
                    | ContractStateKind::Active
                    | ContractStateKind::ReadyToSettle
                    | ContractStateKind::Disputed => {}
                }
                // In every state: a disputed lease is no live charter either.
                if let Some((hull, tenant)) = charter {
                    crate::port_finance_feed::coop_changed(ctx.w, tenant);
                    crate::space::commands::push_helm_panels(ctx, hull, |_, _, person| {
                        person == tenant
                    });
                }
            }
            EconomicEvent::AssetTitleChanged {
                object,
                kind,
                theft,
                ..
            } => {
                // A theft report takes the fleet ship from her commander, and its release gives her
                // back. Only they are told: a frame to anybody else would give the report away.
                if *theft
                    && let Some(commander) =
                        crate::relay_mobile::commander_but_for_theft(ctx.w, *object)
                {
                    crate::space::commands::push_own_cockpit(ctx, commander);
                }
                if moves_the_helm(*kind) && crate::port::ship::hull_view(ctx.w, *object).is_some() {
                    // The event names no holder. The new one commands this ship now, and the old
                    // one may command the ship that they are aboard.
                    crate::space::commands::push_helm_panels(ctx, *object, |w, hull, person| {
                        helm_of(w, person).is_some_and(|helm| {
                            helm.hull == hull
                                || crate::space::commands::hull_aboard_for_actor(w, person)
                                    == Some(helm.hull)
                        })
                    });
                }
            }
            EconomicEvent::TransactionPosted { .. }
            | EconomicEvent::HoldChanged { .. }
            | EconomicEvent::ObligationChanged { .. }
            | EconomicEvent::EscalationOpened { .. } => {}
        }
    }
}

/// **Whether a change to a ship's title record can move who commands her**: her owner, whether the
/// record stands, and to whom she is assigned. Any other change, as a lien or a theft report, may be
/// hidden from her crew, and a frame that shows them nothing new would give it away.
const fn moves_the_helm(kind: AssetEffectKind) -> bool {
    match kind {
        AssetEffectKind::Created
        | AssetEffectKind::TitleTransferred
        | AssetEffectKind::Assigned
        | AssetEffectKind::Unassigned
        | AssetEffectKind::Abandoned
        | AssetEffectKind::WrittenOff => true,
        AssetEffectKind::Encumbered
        | AssetEffectKind::Released
        | AssetEffectKind::MaintenanceSet
        | AssetEffectKind::StolenReported
        | AssetEffectKind::CatalogSet => false,
    }
}

/// A contract reached a terminal state (cut IC13, item 5): the enrolment whose lease
/// it is (`Active` → the IC6 fold; `BuyoutPending` → the buyout's verdict), then the
/// enrolment whose buyout it is (`BuyoutPending` → the verdict).
fn on_terminal(ctx: &mut Ctx<'_>, id: ContractId) {
    let (by_lease, by_buyout) = match ctx.w.module_state::<TacsimStore>() {
        Some(store) => (
            store.enrolment_for_lease(id.0).cloned(),
            store.enrolment_for_buyout(id.0).cloned(),
        ),
        None => return,
    };
    if let Some(e) = by_lease {
        match e.status {
            EnrolmentStatus::Active => revoke(ctx, id),
            EnrolmentStatus::BuyoutPending => crate::port::buyout::settle_buyout(ctx, &e),
            EnrolmentStatus::Graduated | EnrolmentStatus::Revoked => {}
        }
    }
    // Re-read: the lease arm above may have moved the enrolment on.
    let by_buyout = by_buyout.and_then(|e| {
        ctx.w
            .module_state::<TacsimStore>()
            .and_then(|store| store.enrolment_for_buyout(id.0))
            .filter(|now| now.account == e.account)
            .cloned()
    });
    if let Some(e) = by_buyout.filter(|e| e.status == EnrolmentStatus::BuyoutPending) {
        crate::port::buyout::settle_buyout(ctx, &e);
    }
}

/// Fold a terminal lease into its `Active` enrolment.
fn revoke(ctx: &mut Ctx<'_>, lease: ContractId) {
    let Some(enrolment) = ctx
        .w
        .module_state::<TacsimStore>()
        .and_then(|store| store.enrolment_for_lease(lease.0))
        .filter(|e| e.status == EnrolmentStatus::Active)
        .cloned()
    else {
        return;
    };
    // Cut IC13 (item 2): the end is stamped with its cause; the tick's Return arm
    // takes the hull back into the pool once she is docked empty at Ceres (L4).
    let revoked = Enrolment {
        status: EnrolmentStatus::Revoked,
        ended_at: Some(ctx.w.now()),
        ended: Some(EndCause::LeaseEnded),
        ..enrolment
    };
    put_enrolment(ctx, &revoked);
    crate::port_tick::notify(
        ctx,
        revoked.pilot,
        &format!(
            "The Co-op has ended your charter of the {} ({}).",
            revoked.name, revoked.mark
        ),
    );
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample() -> Enrolment {
        Enrolment {
            schema: ENROLMENT_SCHEMA,
            account: mush_core::AccountId::mint("pilot", 1).expect("an account"),
            pilot: ObjId(42),
            programme: CanonicalId::new("coop.first_captain").expect("id"),
            pack: CanonicalId::new("tacsim.pack.lane").expect("id"),
            entry: CanonicalId::new("ceres_port").expect("id"),
            hull: ObjId(500),
            mark: "FPC-D-0401".to_owned(),
            laid_up_name: "Slack Water".to_owned(),
            name: "Salt Moth".to_owned(),
            lease: 7,
            vault: 3,
            credit_account: 11,
            stake_minor: 2_500_000,
            share_permille: 250,
            buyout_minor: 9_000_000,
            enrolled_at: 1_000,
            status: EnrolmentStatus::Active,
            leased_at: 1_000,
            buyout: None,
            ended_at: None,
            ended: None,
            sales: 0,
            margin_minor: 0,
            shares_minor: 0,
        }
    }

    #[test]
    fn ic6_enrolment_wire_is_strict() {
        let e = sample();
        let value = serde_json::to_value(&e).expect("serializes");
        let back: Enrolment = serde_json::from_value(value.clone()).expect("round-trips");
        assert_eq!(back, e);
        assert_eq!(value["status"], "active");
        let mut extra = value.clone();
        extra["surprise"] = serde_json::json!(1);
        assert!(serde_json::from_value::<Enrolment>(extra).is_err());
        // The IC10 counters default.
        let mut bare = value;
        if let Some(map) = bare.as_object_mut() {
            map.remove("sales");
            map.remove("margin_minor");
            map.remove("shares_minor");
        }
        assert_eq!(
            serde_json::from_value::<Enrolment>(bare).expect("defaults"),
            e
        );
        assert!(e.check().is_ok());
        for broken in [
            Enrolment {
                schema: 2,
                ..sample()
            },
            Enrolment {
                name: String::new(),
                ..sample()
            },
            Enrolment {
                mark: "x".repeat(121),
                ..sample()
            },
            Enrolment {
                stake_minor: 0,
                ..sample()
            },
            Enrolment {
                buyout_minor: -1,
                ..sample()
            },
            Enrolment {
                share_permille: 1_001,
                ..sample()
            },
            Enrolment {
                margin_minor: -1,
                ..sample()
            },
        ] {
            assert!(broken.check().is_err(), "{broken:?} passed its check");
        }
    }

    /// Doc 18 cut IC13 item 2 (lead ruling L6): the buyout, the end stamp and its
    /// cause ride the strict schema-1 wire, and `check()` holds them together.
    #[test]
    fn ic13_the_enrolment_carries_its_buyout_and_its_end() {
        let ended = |status, cause: EndCause| Enrolment {
            status,
            buyout: Some(9),
            ended_at: Some(2_000),
            ended: Some(cause),
            ..sample()
        };
        let revoked = EndCause::Revoked {
            by: ObjId(1),
            why: "rules breach".to_owned(),
        };
        let every = [
            ended(EnrolmentStatus::Graduated, EndCause::BoughtOut),
            ended(EnrolmentStatus::Revoked, EndCause::Released),
            ended(EnrolmentStatus::Revoked, EndCause::Dormant),
            ended(EnrolmentStatus::Revoked, revoked.clone()),
            ended(EnrolmentStatus::Revoked, EndCause::LeaseEnded),
            Enrolment {
                status: EnrolmentStatus::BuyoutPending,
                buyout: Some(9),
                ..sample()
            },
            Enrolment {
                leased_at: 5_000,
                ..sample()
            },
        ];
        for e in every {
            assert!(e.check().is_ok(), "{e:?} failed its check");
            let value = serde_json::to_value(&e).expect("serializes");
            let back: Enrolment = serde_json::from_value(value).expect("round-trips");
            assert_eq!(back, e);
        }
        // The wire spelling.
        let value = serde_json::to_value(ended(EnrolmentStatus::Revoked, revoked)).expect("json");
        assert_eq!(
            value["ended"],
            serde_json::json!({"revoked": {"by": 1, "why": "rules breach"}})
        );
        assert_eq!(value["status"], "revoked");
        assert_eq!(value["buyout"], 9);
        assert_eq!(value["ended_at"], 2_000);
        let value =
            serde_json::to_value(ended(EnrolmentStatus::Revoked, EndCause::Dormant)).expect("json");
        assert_eq!(value["ended"], "dormant");
        let value = serde_json::to_value(sample()).expect("json");
        assert_eq!(value["leased_at"], 1_000);
        assert!(value["buyout"].is_null() && value["ended"].is_null());
        // Strict: an unknown field, and an unknown field inside a cause, refuse; the new
        // fields carry no default.
        let mut extra = value.clone();
        extra["graduated_at"] = serde_json::json!(1);
        assert!(serde_json::from_value::<Enrolment>(extra).is_err());
        let mut inner = serde_json::to_value(ended(
            EnrolmentStatus::Revoked,
            EndCause::Revoked {
                by: ObjId(1),
                why: "x".to_owned(),
            },
        ))
        .expect("json");
        inner["ended"]["revoked"]["surprise"] = serde_json::json!(1);
        assert!(serde_json::from_value::<Enrolment>(inner).is_err());
        let mut bare = value;
        if let Some(map) = bare.as_object_mut() {
            map.remove("leased_at");
        }
        assert!(serde_json::from_value::<Enrolment>(bare).is_err());
        // Each new `check()` rule refuses its broken case.
        for broken in [
            // leased_at before enrolled_at.
            Enrolment {
                leased_at: 999,
                ..sample()
            },
            // ended_at without ended, and the reverse.
            Enrolment {
                ended_at: Some(2_000),
                ..sample()
            },
            Enrolment {
                status: EnrolmentStatus::Revoked,
                ended: Some(EndCause::Dormant),
                ..sample()
            },
            // An end on a live enrolment; no end on an ended one.
            Enrolment {
                ended_at: Some(2_000),
                ended: Some(EndCause::Dormant),
                ..sample()
            },
            Enrolment {
                status: EnrolmentStatus::Revoked,
                ..sample()
            },
            // Graduated ⇒ bought out, with its buyout; BuyoutPending ⇒ its buyout.
            ended(EnrolmentStatus::Graduated, EndCause::Dormant),
            Enrolment {
                buyout: None,
                ..ended(EnrolmentStatus::Graduated, EndCause::BoughtOut)
            },
            Enrolment {
                status: EnrolmentStatus::BuyoutPending,
                ..sample()
            },
            // Bought out is a graduate's cause only.
            ended(EnrolmentStatus::Revoked, EndCause::BoughtOut),
            // A revocation's reason is 1..=200 bytes.
            ended(
                EnrolmentStatus::Revoked,
                EndCause::Revoked {
                    by: ObjId(1),
                    why: String::new(),
                },
            ),
            ended(
                EnrolmentStatus::Revoked,
                EndCause::Revoked {
                    by: ObjId(1),
                    why: "x".repeat(MAX_REVOKE_WHY_BYTES + 1),
                },
            ),
        ] {
            assert!(broken.check().is_err(), "{broken:?} passed its check");
        }
    }

    #[test]
    fn ic6_the_enrolment_key_is_the_gateway_account() {
        let a = mush_core::AccountId::mint("pilot", 1).expect("an account");
        let b = mush_core::AccountId::mint("other", 1).expect("an account");
        assert_eq!(
            enrolment_key(a).as_str(),
            format!("tacsim:coop:{}", a.canonical_hash())
        );
        assert_ne!(enrolment_key(a), enrolment_key(b));
        assert!(enrolment_key(a).starts_with(COOP_PREFIX));
    }

    #[test]
    fn ic6_stake_key_is_contract_scoped() {
        let one = stake_key(ContractId(7));
        let two = stake_key(ContractId(8));
        assert_ne!(one, two);
        assert_eq!(one.namespace, "tacsim.backer.stake");
        assert_eq!(one.key, "7");
    }

    #[test]
    fn ic6_hull_names_are_checked() {
        assert_eq!(normalize_name("  Salt   Moth  "), "Salt Moth");
        assert!(name_shape_ok("Salt Moth"));
        assert!(name_shape_ok("O'Hara's Run-2."));
        assert!(name_shape_ok(&"A".repeat(MAX_HULL_NAME_BYTES)));
        assert!(!name_shape_ok(&"A".repeat(MAX_HULL_NAME_BYTES + 1)));
        assert!(!name_shape_ok(""));
        assert!(!name_shape_ok("2nd Wind"));
        assert!(!name_shape_ok("-Dash"));
        assert!(!name_shape_ok("Salt/Moth"));
        assert!(!name_shape_ok("Salt_Moth"));
        assert!(!name_shape_ok("Sält Moth"));
    }

    /// Doc 18 cut IC12 (closes IC6's "the `enrol_gate` unit test shuts on 3 of 8
    /// bindings"): for every binding, a report whose only non-Ready line is that
    /// binding's — in each non-Ready state — shuts the gate on that line iff the
    /// binding is [`gated`]; the sky never shuts it (D-18-50). Since cut P-B
    /// (Q-18-60, R10) the `Bids` line is the one gated binding whose Pending state
    /// leaves the desk open: it shuts on Missing alone, which [`shuts`] says and
    /// this walk pins state by state.
    #[test]
    fn ic12_the_gate_refuses_on_every_gated_line_and_never_on_the_sky() {
        const EVERY: [Binding; 22] = [
            Binding::Lane,
            Binding::Sky,
            Binding::Rate,
            Binding::Treasury,
            Binding::Map,
            Binding::Rooms,
            Binding::Domain,
            Binding::Org,
            Binding::Programme,
            Binding::Hulls,
            Binding::Pools,
            Binding::Listings,
            Binding::Bids,
            Binding::MarketFacts,
            Binding::InventoryFacts,
            Binding::Markers,
            Binding::Geology,
            Binding::Site,
            // Doc 20 cut SM.3a: reported, never gated.
            Binding::Vehicles,
            // Doc 20 cut SM.5: reported, never gated.
            Binding::Licence,
            // Doc 20 cut SM.12a: reported, never gated.
            Binding::Mill,
            // Doc 20 cut SM.12b: reported, never gated.
            Binding::Dispatch,
        ];
        let port = CanonicalId::new("ceres_port").ok();
        let line = |binding, state| ReadinessLine {
            port: port.clone(),
            binding,
            state,
            text: format!("{binding:?} {state:?}"),
        };
        let open = Readiness {
            lines: EVERY
                .iter()
                .map(|binding| line(*binding, LineState::Ready))
                .collect(),
            ..Readiness::default()
        };
        assert!(enrol_gate(&open).is_ok());
        for binding in EVERY {
            let ungated = matches!(
                binding,
                Binding::Sky
                    | Binding::Markers
                    | Binding::Geology
                    | Binding::Site
                    | Binding::Vehicles
                    | Binding::Licence
                    | Binding::Mill
                    | Binding::Dispatch
            );
            assert_eq!(gated(binding), !ungated, "{binding:?}");
            for state in [LineState::Pending, LineState::Missing, LineState::Flagged] {
                let mut report = open.clone();
                for row in &mut report.lines {
                    if row.binding == binding {
                        row.state = state;
                    }
                }
                // Cut P-B (Q-18-60): the Bids line gates on Missing alone.
                let expected_shut =
                    gated(binding) && (binding != Binding::Bids || state == LineState::Missing);
                assert_eq!(
                    shuts(&line(binding, state)),
                    expected_shut,
                    "{binding:?} {state:?}"
                );
                if binding == Binding::Bids && state != LineState::Missing {
                    assert!(
                        enrol_gate(&report).is_ok(),
                        "a funds-pending or re-posting bid leaves the desk open ({state:?})"
                    );
                    assert!(
                        !report.is_ready(),
                        "the summary still counts the pending bid"
                    );
                } else if gated(binding) {
                    let refused = enrol_gate(&report).expect_err("the gate shuts");
                    assert_eq!((refused.binding, refused.state), (binding, state));
                } else {
                    assert!(
                        enrol_gate(&report).is_ok(),
                        "the sky and the marker headroom are reported, never gated"
                    );
                    assert!(
                        !report.is_ready(),
                        "the summary still counts the sky and the markers"
                    );
                }
            }
        }
    }

    /// **Doc 20 cut SM.2 (lead override 3)**: no line of a mining site's port shuts the
    /// desk, in any state — its Map, Rooms, Domain and Site lines are reported only — while
    /// the very same lines of a station still shut it.
    /// **The owner's 2026-11-17 ruling**: the shipped programme's recall window is seven real
    /// days, which the help states as 168 IC days at the live 24:1 clock; a change to either
    /// fails here until the other follows.
    #[test]
    fn coop_the_shipped_recall_window_is_a_real_week() {
        let doc: serde_json::Value = serde_json::from_str(crate::definitions::content::LANE_JSON)
            .unwrap_or_else(|error| panic!("the lane is JSON: {error}"));
        let days = &doc["entries"]["ceres_port"]["def"]["programme"]["dormancy_real_days"];
        assert_eq!(days, &serde_json::json!(7), "the recall window, real days");
        assert!(COOP_HELP.contains("a real week (168 IC days at the live 24:1 clock)"));
        assert!(REGISTRAR_LINE.contains("Go a real week without a departure"));
    }

    #[test]
    fn sm2_a_sites_lines_never_gate_enrolment() {
        let site = CanonicalId::new("ahuna_port").ok();
        let station = CanonicalId::new("ceres_port").ok();
        let line = |port: &Option<CanonicalId>, binding, state| ReadinessLine {
            port: port.clone(),
            binding,
            state,
            text: format!("{binding:?} {state:?}"),
        };
        let mut sites = std::collections::BTreeSet::new();
        if let Some(site) = &site {
            sites.insert(site.clone());
        }
        for binding in [Binding::Map, Binding::Rooms, Binding::Domain, Binding::Site] {
            for state in [LineState::Pending, LineState::Missing, LineState::Flagged] {
                let report = Readiness {
                    lines: vec![line(&site, binding, state)],
                    sites: sites.clone(),
                };
                assert!(enrol_gate(&report).is_ok(), "{binding:?} {state:?}");
                assert!(!report.is_ready(), "the summary still counts it");
                let station_report = Readiness {
                    lines: vec![line(&station, binding, state)],
                    sites: sites.clone(),
                };
                assert_eq!(
                    enrol_gate(&station_report).is_err(),
                    gated(binding),
                    "a station's {binding:?} line gates as before"
                );
            }
        }
    }
}
