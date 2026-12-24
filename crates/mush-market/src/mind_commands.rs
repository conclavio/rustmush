//! 17g C2c (C2 plan §2.4): the market's bounded read behind the line-mode
//! `+minds` commands, and the entitlement actions those commands wrap.
//!
//! **The read.** `MarketCommandReader` is an `OwnerReadService` over the
//! entitlement owner's own listing family (descriptor `owner_read`
//! `mind_market_commands` v2 since doc 17h M8f's procurement kinds), granted to TacSim alone. It is registered
//! whenever the market composes personal entitlements (`MarketModule::
//! with_mind_entitlements`). Every kind is free of the seller, the author,
//! any account, revision, rating or digest: a listing row becomes a
//! `PublicListingView` (`EntitlementListingV1::command_view`) and nothing
//! else of it leaves.
//!
//! - `AtCounter`: whether the actor stands at a venue the entitlement policy
//!   admits, by exactly the gate the List, Quote, Fund and Grant offers use
//!   (`EntitlementGuard::current`).
//! - `Listings { after }`: up to `LISTINGS_PER_PAGE` (20) current listings
//!   of both protocols in key order, after an optional listing, and the
//!   cursor of the next page. "Current" is two tests (doc 44 MW.2, Q-44-15):
//!   `current_policy` (the price, cuts and policy are the deployment's now)
//!   and the Roll's own answer that the listing can still be sold
//!   (`EntitlementPurchaseWriter::sellable`: not withdrawn, not recalled, not
//!   lapsed with its seller's or its parent's licence, not moved with its
//!   charter), so a dead listing leaves the counter, its code stops
//!   resolving, and the House agent's list (`ProcurementListings`) drops it.
//!   The Roll's answer is slimmer than a quote's read (a quote still runs
//!   the whole of `current_listing` against Roll's facts), and it is paid
//!   for out of this read's own budget (`Budget`): a page that meets many
//!   dead listings may come back short, or empty, with a cursor to go on
//!   from. Away from a counter it is `Refused`.
//! - `ListingByCode { code }`: exactly `CODE_CHARACTERS` (8) characters of a
//!   publication token's text. One scan of `CODE_ROWS` (2) rows after the
//!   code, in which only current rows count (17g C2e; current as `Listings`
//!   means it, the Roll's answer included): no current key
//!   starting with it is `Refused`; one current is `One`, whatever stale row
//!   sits beside it; two current are `Ambiguous`. When both scanned rows
//!   share the code and the family goes on, one probe of the next row tells
//!   whether a third shares it too (then `Ambiguous`), so a `One` is always
//!   the only current listing with the code (`by_code`). No other length is
//!   answered, so no more than the 32 bits `+minds` prints of a token is ever
//!   answerable. It needs no counter (`+minds/buy/refund` works anywhere).
//! - `ListingsAfter { code }` (the C2c fix round, reviewer F4): the page after
//!   the listing a `MORE` cursor names, for `+minds/next`. A `Listings` read
//!   that spends its scan budget on listings that are no longer current
//!   (insert-only rows a policy change left behind) hands back the last
//!   *scanned* key as its cursor, which may be such a listing, so this kind
//!   resolves its code to the first key starting with it, current or not
//!   (one scan of `CODE_ROWS`; none is `Refused`), then pages on with one
//!   scan fewer. A stale listing's code is no secret: it was a public listing
//!   at a counter, and only its existence is answered, never its terms.
//!   Away from a counter it is `Refused`.
//!
//! **The actor's own records (17g C2g, the C2e plan §4.1 items 1 and 4),**
//! over 17g C2f's owner indexes, each written inside the money transaction
//! it follows. Every one answers for `ctx.actor` alone, from the actor's own
//! index row and one batched point read of the rows it names, so another
//! actor's records are never read, and are absent exactly as none are:
//! - `OwnPurchase { code }`: the actor's own quote and funded purchase on the
//!   listing `code` names, matched against the listing token each of the
//!   actor's OWN indexed quotes and operations names
//!   (`market_mind_entitlement_actors`), current listing or not, so a
//!   listing withdrawn after Fund can still be completed or refunded. It
//!   never calls `by_code`: another actor's purchase is the same `None` as
//!   none. At most `MAX_BUYER_QUOTES` + `MAX_BUYER_PURCHASES` rows, three
//!   reads. Its view also names the actor's most recently quoted own record
//!   there (`OwnPurchaseView::latest`), `+minds/buy`'s key subject.
//! - `OwnOpen`: every funded purchase the actor has open (the `+minds/
//!   holdings` waiting lines), with its listing's code, whatever the
//!   listing's currency (a withdrawn listing's escrow is still the actor's).
//! - `OwnQuotes` (17g C3a, the C3 plan §2.3): every quote that the actor made,
//!   for themselves or for a named organization, on that buyer's index row
//!   (at most `MAX_BUYER_QUOTES`), live or expired, newest first
//!   (by `quoted_at_utc`, then token), each with its listing's code, frozen
//!   price and expiry: the `mind.market` panel's own strip, which no other
//!   kind answers (`OwnPurchase` is keyed by a code the panel does not
//!   have). No token, seller, account or digest; it needs no counter.
//! - `ResaleOffers { licence }`: the live seller offers naming the actor on
//!   that licence (`market_mind_paid_resale_buyer_offers` keyed by the
//!   actor and the licence, then each offer row, whose named buyer and
//!   licence are checked), expired ones left out; a licence nobody offered
//!   the actor (a foreign one included) answers the empty list, as a missing
//!   one does. Each view carries the acceptance step (`ResaleKind::Accept`
//!   or `Fund`) by the provider's own claim test, taken from Roll
//!   (`mush_roll::commerce::paid_resale::reader::resale_step`) only for a
//!   licence on which an offer naming the actor was found, so the step is
//!   built on the offer's committed evidence and is no oracle for anyone
//!   else (the C2d fix round's reviewers C2D-R2 and C2D-R3).
//!
//! - `OwnOffers` (doc 53 unit CL.23): the same offers on every license, for a
//!   list of what the actor was offered: by license, on at most
//!   `OWN_OFFER_LICENCES` of them, and whether there are more. A row whose
//!   offers have all expired stays in the index, and is passed over.
//! - `RenewalOffers { operations }` (doc 53 unit CL.23): the frozen terms of
//!   those of the named renewals that are drafted offers to the actor, or to
//!   an organization they read for: the renewal services' own holder rule. The
//!   names are the pending operations that the Roll's paid holdings give.
//!
//! No own view carries the seller, an account, a digest or another buyer.
//!
//! **Capacity and the grant.** This is a second market-side owner-read
//! service: on the format-2 Active named launch it is one of its 33 services. 17g
//! C2e raised both owner-read caps to 48 (the lead's ruling R1) and TacSim
//! requests the read through `MarketCommandReader::request` in its
//! `register`, beside the entitlement holdings' grants, whenever it composes
//! the line-mode mind commands (the format-2 Active launch only); the launch
//! then holds 33 services and 35 grants (with the scoped passenger facts). A House-only launch requests
//! nothing.

use crate::mind_entitlement::{
    EntitlementActorIndex, EntitlementConfig, EntitlementGuard, EntitlementListingV1,
    EntitlementPurchaseV1, EntitlementQuoteV1, Families, current_policy,
};
use crate::mind_paid_resale::{MindPaidResaleOffer, ResaleBuyerOffers};
use mush_core::mechanics::{
    DefinitionDescriptor, DefinitionId, DefinitionKind, DefinitionRegistry,
    DefinitionRegistryBuilder, OwnerId,
};
use mush_core::read_service::{
    OwnerReadContext, OwnerReadError, OwnerReadHandle, OwnerReadService,
};
use mush_core::{CommitToken, DefinitionRef, ModError, ObjId, Registrar};
use mush_economy::managed_entitlement::EntitlementProtocol;
use mush_roll::commerce::entitlement::writer::EntitlementPurchaseWriter;
use mush_roll::commerce::entitlement::{SELLABLE_READS, SELLABLE_SUBJECTS, Sellable};
use mush_roll::commerce::paid::PaidForm;
use mush_roll::commerce::purchase::PurchasePhase;
use mush_roll::commerce::rating::RatingClass;
use mush_roll::commerce::{CharterId, LicenceId};
use serde::Serialize;
use std::collections::BTreeSet;
use std::sync::Arc;

/// The largest `Listings` page.
pub const LISTINGS_PER_PAGE: usize = 20;
/// The exact length of a listing code: the first characters of the
/// publication token's text, as `+minds` prints them.
pub const CODE_CHARACTERS: usize = 8;
/// The rows one code lookup reads: enough to tell one from two.
pub const CODE_ROWS: usize = 2;
/// One listing scan's rows, and the most scans one `Listings` read makes
/// (`SCAN_ROWS * SCANS` = 512 = `MAX_OWNER_READ_ROWS`). `ListingsAfter`
/// spends `CODE_ROWS` on its cursor first, so it pages with `SCANS - 1`.
const SCAN_ROWS: usize = 64;
const SCANS: usize = 8;
/// Doc 44 MW.2: the fewest listings one question to the Roll asks about once
/// a page is nearly full (a question costs its reads whatever its size, so
/// asking one listing at a time would spend the read's reads on a run of
/// dead listings).
const SELLABLE_BATCH: usize = 8;

/// Doc 44 MW.2: what one read may still spend. Core gives every owner read
/// `MAX_OWNER_READS` reads and `MAX_OWNER_READ_ROWS` rows and fails the whole
/// read past either, and the listing scans alone could spend every row
/// (`SCAN_ROWS * SCANS`). The Roll's answer for each current listing comes
/// out of the same allowance, so the page loop counts what it asks for and
/// stops with a cursor before it would ask for more than is left.
#[derive(Clone, Copy, Debug)]
pub(crate) struct Budget {
    reads: usize,
    rows: usize,
}
impl Budget {
    pub(crate) const fn new() -> Self {
        Self {
            reads: mush_core::read_service::MAX_OWNER_READS as usize,
            rows: mush_core::read_service::MAX_OWNER_READ_ROWS as usize,
        }
    }
    /// Take `reads` reads and `rows` rows, or nothing when either is short.
    const fn spend(&mut self, reads: usize, rows: usize) -> bool {
        if self.reads < reads || self.rows < rows {
            return false;
        }
        self.reads -= reads;
        self.rows -= rows;
        true
    }
}

fn error(e: impl std::fmt::Display) -> ModError {
    ModError::msg(e.to_string())
}

/// The two entitlement protocols a command can wrap: original v3 and
/// derived v1 (17g C2 plan §2.2: `@mind/publish` lists v3 only).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Protocol {
    Original,
    Derived,
}
impl Protocol {
    pub(crate) const fn of(protocol: EntitlementProtocol) -> Self {
        match protocol {
            EntitlementProtocol::OriginalV3 => Self::Original,
            EntitlementProtocol::DerivedV1 => Self::Derived,
        }
    }
    /// The definition id prefix and version of this protocol's actions.
    const fn key(self) -> (&'static str, u32) {
        match self {
            Self::Original => ("original", 3),
            Self::Derived => ("derived", 1),
        }
    }
}

/// One step of the entitlement purchase a command submits.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Step {
    List,
    Quote,
    Fund,
    Grant,
    Refund,
}
impl Step {
    /// The registered action id's verb (`mind_entitlement::actions`'
    /// presentation table: fund is `purchase_*`, grant is `settle_*`).
    const fn id(self) -> &'static str {
        match self {
            Self::List => "list",
            Self::Quote => "quote",
            Self::Fund => "purchase",
            Self::Grant => "settle",
            Self::Refund => "refund",
        }
    }
}

/// A listing's paid form, as the commands print it.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum ListingForm {
    Sealed,
    Open,
    OpenResale,
}
impl ListingForm {
    pub(crate) const fn of(form: PaidForm) -> Self {
        match form {
            PaidForm::Sealed {} => Self::Sealed,
            PaidForm::Open {} => Self::Open,
            PaidForm::OpenResale {} => Self::OpenResale,
        }
    }
}

/// 17g C2c: the entitlement actions the market commands wrap, captured from
/// the live definition registry. A captured reference is a selector only:
/// `Ctx::submit_authoritative` resolves it against the actor's own projected
/// offers and the provider rechecks every authority (C2 plan §2.1).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct MarketCommandActions {
    actions: Vec<(Protocol, Step, DefinitionRef)>,
    /// 17g C2d: the paid-resale Offer, Accept and Fund, in that order.
    resale: [Option<DefinitionRef>; 3],
}

/// 17g C2d (C2 plan §2.6): one step of a named paid-licence resale the
/// commands submit. The seller's `+minds/resell` is `Offer`; the named
/// buyer's `+minds/resell/accept` is `Accept` when the licence has no open
/// paid claim and `Fund` otherwise (the provider's own test; Roll's
/// `ResaleStep` read that answers which is held with the accept, the C2d
/// fix round).
///
/// 17g C2g: a `ResaleOffers` view carries the named buyer's step, `Accept`
/// or `Fund`, by the provider's own claim test (Roll's
/// `mush_roll::commerce::paid_resale::reader::resale_step`, asked only once
/// an offer naming the actor was found).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum ResaleKind {
    Offer,
    Accept,
    Fund,
}
impl ResaleKind {
    /// The registered action id (`mush_roll::commerce::paid_resale::protocol`).
    const fn id(self) -> &'static str {
        use mush_roll::commerce::paid_resale::protocol;
        match self {
            Self::Offer => protocol::OFFER,
            Self::Accept => protocol::ACCEPT,
            Self::Fund => protocol::FUND,
        }
    }
    const fn index(self) -> usize {
        match self {
            Self::Offer => 0,
            Self::Accept => 1,
            Self::Fund => 2,
        }
    }
}
impl MarketCommandActions {
    /// Read each wrapped action from the registry: owner `market`, kind
    /// `action`, `<step>_<protocol>_mind` at the protocol's version. A key
    /// the market did not register, or registered twice, is absent.
    #[must_use]
    pub fn capture(definitions: &DefinitionRegistry) -> Self {
        let mut actions = Vec::new();
        for protocol in [Protocol::Original, Protocol::Derived] {
            let (product, version) = protocol.key();
            for step in [
                Step::List,
                Step::Quote,
                Step::Fund,
                Step::Grant,
                Step::Refund,
            ] {
                let id = format!("{}_{product}_mind", step.id());
                let mut found = definitions
                    .iter()
                    .map(|entry| entry.reference())
                    .filter(|r| {
                        let key = r.key();
                        key.owner.as_str() == crate::NS
                            && key.kind.as_str() == "action"
                            && key.id.as_str() == id
                            && r.version() == version
                    });
                if let (Some(reference), None) = (found.next(), found.next()) {
                    actions.push((protocol, step, reference.clone()));
                }
            }
        }
        // 17g C2d: the paid-resale steps, owner `market`, version 1.
        let mut resale: [Option<DefinitionRef>; 3] = [None, None, None];
        for kind in [ResaleKind::Offer, ResaleKind::Accept, ResaleKind::Fund] {
            let mut found = definitions
                .iter()
                .map(|entry| entry.reference())
                .filter(|r| {
                    let key = r.key();
                    key.owner.as_str() == crate::NS
                        && key.kind.as_str() == "action"
                        && key.id.as_str() == kind.id()
                        && r.version() == 1
                });
            if let (Some(reference), None) = (found.next(), found.next())
                && let Some(slot) = resale.get_mut(kind.index())
            {
                *slot = Some(reference.clone());
            }
        }
        Self { actions, resale }
    }
    /// 17g C2d: the registered paid-resale action of `kind`, or `None` when
    /// this composition does not register it (the command refuses
    /// `NOT_OPEN`).
    #[must_use]
    pub fn resale(&self, kind: ResaleKind) -> Option<DefinitionRef> {
        self.resale.get(kind.index()).cloned().flatten()
    }
    /// The registered action of `step` in `protocol`, or `None` when this
    /// composition does not register it (the command refuses `NOT_OPEN`).
    #[must_use]
    pub fn entitlement(&self, protocol: Protocol, step: Step) -> Option<DefinitionRef> {
        self.actions
            .iter()
            .find(|(p, s, _)| *p == protocol && *s == step)
            .map(|(_, _, reference)| reference.clone())
    }
}

/// What `+minds` may show of one current listing (C2 plan §2.8). The charter
/// is a public Roll entry; the name is read from Roll by the command. There
/// is no seller, author, account, revision, rating or digest.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct PublicListingView {
    pub(crate) publication: CommitToken,
    pub(crate) protocol: Protocol,
    pub(crate) charter: CharterId,
    pub(crate) class: RatingClass,
    pub(crate) form: ListingForm,
    pub(crate) transferable: bool,
    pub(crate) term_seconds: i64,
    pub(crate) grace_seconds: i64,
    pub(crate) price_minor: i64,
    pub(crate) levy_permille: u16,
    pub(crate) venue_permille: u16,
    pub(crate) parent_royalty_permille: u16,
    pub(crate) derived: bool,
}
impl PublicListingView {
    /// The listing's publication token (the Quote's `listing`).
    #[must_use]
    pub const fn publication(&self) -> CommitToken {
        self.publication
    }
    /// Its code: the first `CODE_CHARACTERS` characters of the token text.
    #[must_use]
    pub fn code(&self) -> String {
        self.publication
            .to_string()
            .chars()
            .take(CODE_CHARACTERS)
            .collect()
    }
    #[must_use]
    pub const fn protocol(&self) -> Protocol {
        self.protocol
    }
    #[must_use]
    pub const fn charter(&self) -> CharterId {
        self.charter
    }
    /// The class a buyer's licence carries ("class II and above").
    #[must_use]
    pub const fn class(&self) -> RatingClass {
        self.class
    }
    #[must_use]
    pub const fn form(&self) -> ListingForm {
        self.form
    }
    /// The frozen product's transferability (the author's mark under the
    /// deployment policy, 17g C2b).
    #[must_use]
    pub const fn transferable(&self) -> bool {
        self.transferable
    }
    #[must_use]
    pub const fn term_seconds(&self) -> i64 {
        self.term_seconds
    }
    #[must_use]
    pub const fn grace_seconds(&self) -> i64 {
        self.grace_seconds
    }
    #[must_use]
    pub const fn price_minor(&self) -> i64 {
        self.price_minor
    }
    #[must_use]
    pub const fn levy_permille(&self) -> u16 {
        self.levy_permille
    }
    #[must_use]
    pub const fn venue_permille(&self) -> u16 {
        self.venue_permille
    }
    #[must_use]
    pub const fn parent_royalty_permille(&self) -> u16 {
        self.parent_royalty_permille
    }
    #[must_use]
    pub const fn derived(&self) -> bool {
        self.derived
    }
}

/// One bounded request. There is deliberately no Deserialize: only the
/// granted TacSim command adapter builds one.
#[derive(Serialize)]
pub struct MarketCommandRequest {
    kind: ReadKind,
}
#[derive(Serialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
enum ReadKind {
    AtCounter,
    Listings {
        after: Option<CommitToken>,
    },
    ListingByCode {
        code: String,
    },
    ListingsAfter {
        code: String,
    },
    OwnPurchase {
        code: String,
        /// M8c B3: the organisation whose records (the actor acting for it)
        /// the read answers; absent, the actor's own.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        org: Option<mush_org::OrgId>,
    },
    OwnOpen {
        #[serde(default, skip_serializing_if = "Option::is_none")]
        org: Option<mush_org::OrgId>,
    },
    ResaleOffers {
        licence: LicenceId,
    },
    /// Doc 53 unit CL.23.
    OwnOffers,
    /// Doc 53 unit CL.23.
    RenewalOffers {
        operations: Vec<RenewalRef>,
    },
    OwnQuotes {
        /// Doc 53 unit CL.23: as `OwnPurchase`'s.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        org: Option<mush_org::OrgId>,
    },
    /// Doc 17h §3 M8f: GOD only (`procurement`).
    ProcurementListings {
        after: Option<CommitToken>,
    },
    /// Doc 17h §3 M8f: GOD only; the agent's own quote and funded purchase
    /// on one listing, from the organisation's row (H1).
    ProcurementPurchase {
        agent: ObjId,
        listing: CommitToken,
        org: mush_org::OrgId,
    },
    /// Doc 17h §3 M8f: GOD only; `OwnOpen` on the organisation's row, read
    /// as its agent.
    ProcurementOpen {
        agent: ObjId,
        org: mush_org::OrgId,
    },
    /// Doc 17h §3 M8f: GOD only; one purchase's phase and facts.
    ProcurementOperation {
        operation: CommitToken,
    },
}
impl MarketCommandRequest {
    /// Doc 17h §3 M8f: GOD only; the current listings with their revision
    /// and rating, after `after` (`procurement::listings`).
    #[must_use]
    pub const fn procurement_listings(after: Option<CommitToken>) -> Self {
        Self {
            kind: ReadKind::ProcurementListings { after },
        }
    }
    /// Doc 17h §3 M8f: GOD only; the agent's OWN newest quote and funded
    /// purchase on `listing`, from the organisation's buyer index row, read as
    /// `agent`, whose grant the read re-asks (`org_holder::reads_for`).
    /// Another member's record on the listing is not the agent's (H1).
    #[must_use]
    pub const fn procurement_purchase(
        agent: ObjId,
        listing: CommitToken,
        org: mush_org::OrgId,
    ) -> Self {
        Self {
            kind: ReadKind::ProcurementPurchase {
                agent,
                listing,
                org,
            },
        }
    }
    /// Doc 17h §3 M8f: GOD only; the organisation's open funded purchases,
    /// read as `agent`.
    #[must_use]
    pub const fn procurement_open(agent: ObjId, org: mush_org::OrgId) -> Self {
        Self {
            kind: ReadKind::ProcurementOpen { agent, org },
        }
    }
    /// Doc 17h §3 M8f: GOD only; one purchase's phase and facts.
    #[must_use]
    pub const fn procurement_operation(operation: CommitToken) -> Self {
        Self {
            kind: ReadKind::ProcurementOperation { operation },
        }
    }
    /// 17g C3a: every quote on the actor's own index row, newest first.
    #[must_use]
    pub const fn own_quotes() -> Self {
        Self::own_quotes_for(None)
    }
    /// Doc 53 unit CL.23: `own_quotes` for the organization `org`, as `own_purchase_for`.
    #[must_use]
    pub const fn own_quotes_for(org: Option<mush_org::OrgId>) -> Self {
        Self {
            kind: ReadKind::OwnQuotes { org },
        }
    }
    /// 17g C2g: the actor's own quote and funded purchase on the listing
    /// whose code is `code`, through the actor's own index only.
    #[must_use]
    pub fn own_purchase(code: &str) -> Self {
        Self::own_purchase_for(code, None)
    }
    /// M8c B3: `own_purchase` over the actor's records for the organisation
    /// `org` (`Holder::Organization { org, acting: actor }`), or, with
    /// `None`, its own (`Holder::Character`); the two never mix.
    #[must_use]
    pub fn own_purchase_for(code: &str, org: Option<mush_org::OrgId>) -> Self {
        Self {
            kind: ReadKind::OwnPurchase {
                code: code.to_owned(),
                org,
            },
        }
    }
    /// 17g C2g: every funded purchase the actor has open.
    #[must_use]
    pub const fn own_open() -> Self {
        Self::own_open_for(None)
    }
    /// M8c B3: `own_open` for the organisation `org`, as `own_purchase_for`.
    #[must_use]
    pub const fn own_open_for(org: Option<mush_org::OrgId>) -> Self {
        Self {
            kind: ReadKind::OwnOpen { org },
        }
    }
    /// 17g C2g: the live resale offers naming the actor on `licence`.
    #[must_use]
    pub const fn resale_offers(licence: LicenceId) -> Self {
        Self {
            kind: ReadKind::ResaleOffers { licence },
        }
    }
    /// Doc 53 unit CL.23: the live resale offers naming the actor, whatever the license.
    #[must_use]
    pub const fn own_offers() -> Self {
        Self {
            kind: ReadKind::OwnOffers,
        }
    }
    /// Doc 53 unit CL.23: the terms of the drafted renewal offers among `operations`, at most
    /// `MAX_RENEWAL_OFFERS` of them.
    #[must_use]
    pub const fn renewal_offers(operations: Vec<RenewalRef>) -> Self {
        Self {
            kind: ReadKind::RenewalOffers { operations },
        }
    }
    /// Whether the actor stands at an admitting counter.
    #[must_use]
    pub const fn at_counter() -> Self {
        Self {
            kind: ReadKind::AtCounter,
        }
    }
    /// The current listings after `after` (from the first with `None`).
    #[must_use]
    pub const fn listings(after: Option<CommitToken>) -> Self {
        Self {
            kind: ReadKind::Listings { after },
        }
    }
    /// The current listing whose token text starts with `code`.
    #[must_use]
    pub fn listing_by_code(code: &str) -> Self {
        Self {
            kind: ReadKind::ListingByCode {
                code: code.to_owned(),
            },
        }
    }
    /// The current listings after the listing `code` names, current or not:
    /// `+minds/next <code>` with the cursor a `MORE` line printed.
    #[must_use]
    pub fn listings_after(code: &str) -> Self {
        Self {
            kind: ReadKind::ListingsAfter {
                code: code.to_owned(),
            },
        }
    }
}

/// One `Listings` page and the listing to page after, when there is more.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct ListingsPage {
    rows: Vec<PublicListingView>,
    next: Option<CommitToken>,
}
impl ListingsPage {
    #[must_use]
    pub fn rows(&self) -> &[PublicListingView] {
        &self.rows
    }
    /// Where the next page starts, `None` at the end: the last row's token
    /// when a further current listing exists, or, when the scan budget ended
    /// before the family did, the last listing scanned, current or not (so a
    /// page can be empty and still go on). `+minds` prints its code in `MORE`
    /// and `ListingsAfter` resolves it.
    #[must_use]
    pub const fn next(&self) -> Option<CommitToken> {
        self.next
    }
}

/// A code lookup's answer.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "found", rename_all = "snake_case")]
pub enum CodeLookup {
    One(PublicListingView),
    Ambiguous,
}

/// 17g C2g: the actor's own unfunded quote on a listing: its token (the
/// Fund's `quote`), its frozen price and when it stops being fundable (world
/// UTC seconds; the provider refuses a Fund at or after it). It may have
/// expired: an abandoned quote stays indexed until the actor's next Quote.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct OwnQuoteView {
    quote: CommitToken,
    price_minor: i64,
    expires_at_utc: i64,
}
impl OwnQuoteView {
    #[must_use]
    pub const fn quote(&self) -> CommitToken {
        self.quote
    }
    #[must_use]
    pub const fn price_minor(&self) -> i64 {
        self.price_minor
    }
    #[must_use]
    pub const fn expires_at_utc(&self) -> i64 {
        self.expires_at_utc
    }
}

/// 17g C2g: the actor's own record on one listing (`OwnPurchase`): the
/// listing's code and protocol, the NEWEST indexed quote on it the actor
/// made itself (live or expired; on an organisation's row another member's
/// quote is never this one: M8f round 2) and the earliest-quoted funded
/// purchase on it (its operation
/// token, the Grant's and Refund's `operation`). At least one of the two is
/// present. No seller, account, digest or other buyer.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct OwnPurchaseView {
    code: String,
    protocol: Protocol,
    quote: Option<OwnQuoteView>,
    funded: Option<CommitToken>,
    latest: CommitToken,
}
impl OwnPurchaseView {
    /// The listing's code, as the actor typed it.
    #[must_use]
    pub fn code(&self) -> &str {
        &self.code
    }
    /// The entitlement protocol the steps submit through.
    #[must_use]
    pub const fn protocol(&self) -> Protocol {
        self.protocol
    }
    #[must_use]
    pub const fn quote(&self) -> Option<OwnQuoteView> {
        self.quote
    }
    /// The funded purchase's operation token, when the actor has paid.
    #[must_use]
    pub const fn funded(&self) -> Option<CommitToken> {
        self.funded
    }
    /// 17g C2g (the C2g fix round 2, reviewers correctness/C2G-R2-1,
    /// conformance/F1 and tests/T-1): the token of the actor's most recently
    /// quoted own record on the listing, among ALL its indexed quotes and
    /// funded purchases there: a quote's own token or a funded purchase's
    /// operation token, ordered by the quote's `quoted_at_utc`, a quote
    /// before a purchase quoted in the same second (a purchase's quote was
    /// quoted before the purchase's Fund), then by token. Every Quote and
    /// every Fund the actor commits on the listing makes it a token never
    /// seen there before; a Grant or a Refund, which take a funded purchase
    /// out of the index, can make it an earlier record's token again.
    /// `+minds/buy`'s idempotency subject (tacsim's `buy_key`).
    #[must_use]
    pub const fn latest(&self) -> CommitToken {
        self.latest
    }
}

/// 17g C2g: one funded purchase the actor has open (`OwnOpen`): its
/// operation token, its listing's code and its protocol.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct OwnOpenView {
    operation: CommitToken,
    code: String,
    protocol: Protocol,
}
impl OwnOpenView {
    #[must_use]
    pub const fn operation(&self) -> CommitToken {
        self.operation
    }
    #[must_use]
    pub fn code(&self) -> &str {
        &self.code
    }
    #[must_use]
    pub const fn protocol(&self) -> Protocol {
        self.protocol
    }
}

/// 17g C3a: one quote on the actor's own index row (`OwnQuotes`): its
/// listing's code, its frozen price and when it stops being fundable (world
/// UTC seconds; it may have expired). No quote token: a typed `Pay` names
/// the code, and `/buy/pay` resolves the newest live quote there itself.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct OwnQuoteRowView {
    code: String,
    price_minor: i64,
    expires_at_utc: i64,
}
impl OwnQuoteRowView {
    /// The listing's code, as `+minds` prints it.
    #[must_use]
    pub fn code(&self) -> &str {
        &self.code
    }
    #[must_use]
    pub const fn price_minor(&self) -> i64 {
        self.price_minor
    }
    #[must_use]
    pub const fn expires_at_utc(&self) -> i64 {
        self.expires_at_utc
    }
}

/// 17g C2g: one live seller offer naming the actor on a licence
/// (`ResaleOffers`): its token (the Accept's and Fund's `offer`), the frozen
/// price, when it expires (world UTC seconds; the economy refuses an
/// acceptance at or after it) and the acceptance step by the provider's own
/// claim test. No seller, account, digest or other buyer.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct ResaleOfferView {
    offer: CommitToken,
    price_minor: i64,
    expires_at_utc: i64,
    step: ResaleKind,
}
impl ResaleOfferView {
    #[must_use]
    pub const fn offer(&self) -> CommitToken {
        self.offer
    }
    #[must_use]
    pub const fn price_minor(&self) -> i64 {
        self.price_minor
    }
    #[must_use]
    pub const fn expires_at_utc(&self) -> i64 {
        self.expires_at_utc
    }
    /// `ResaleKind::Accept` or `ResaleKind::Fund`.
    #[must_use]
    pub const fn step(&self) -> ResaleKind {
        self.step
    }
}

/// The licenses whose offers one `OwnOffers` read answers.
pub const OWN_OFFER_LICENCES: usize = 32;
/// The renewals one `RenewalOffers` read answers: more than one page of holdings has.
pub const MAX_RENEWAL_OFFERS: usize = 32;

/// Doc 53 unit CL.23: one renewal operation by its token, and which service's it is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct RenewalRef {
    /// Whether it renews a House Pin.
    pub house: bool,
    /// The operation, as the paid holding names it.
    pub operation: CommitToken,
}

/// Doc 53 unit CL.23: one live seller offer naming the actor (`OwnOffers`): the license that it
/// sells, its frozen price and when it expires, in world UTC seconds.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct OwnOfferView {
    pub licence: LicenceId,
    pub price_minor: i64,
    pub expires_at_utc: i64,
}

/// Doc 53 unit CL.23: a drafted renewal offer (`RenewalOffers`), as `+minds/renew` prints it: its
/// frozen price, the length of the term it buys and when it closes, in world IC seconds.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
pub struct RenewalOfferView {
    pub operation: CommitToken,
    pub price_minor: i64,
    pub term_seconds: i64,
    pub expires_ic: i64,
}

/// One result per request kind.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub enum MarketCommandResult {
    AtCounter {
        here: bool,
    },
    Listings(ListingsPage),
    ListingByCode(CodeLookup),
    /// 17g C2g: `OwnPurchase`, `None` when the actor has no record on it.
    OwnPurchase {
        found: Option<OwnPurchaseView>,
    },
    /// 17g C2g: `OwnOpen`, in operation token order.
    OwnOpen {
        open: Vec<OwnOpenView>,
    },
    /// 17g C2g: `ResaleOffers`, in offer token order.
    ResaleOffers {
        offers: Vec<ResaleOfferView>,
    },
    /// Doc 53 unit CL.23: `OwnOffers`, by license and offer token.
    OwnOffers {
        offers: Vec<OwnOfferView>,
        /// Whether the actor has offers on further licenses, or may have: the read ended
        /// before their index did.
        more: bool,
    },
    /// Doc 53 unit CL.23: `RenewalOffers`: only those that are a drafted offer to the actor.
    RenewalOffers {
        offers: Vec<RenewalOfferView>,
    },
    /// 17g C3a: `OwnQuotes`, newest first.
    OwnQuotes {
        quotes: Vec<OwnQuoteRowView>,
    },
    /// Doc 17h §3 M8f: `ProcurementListings`.
    ProcurementListings(procurement::ProcurementListingsPage),
    /// Doc 17h §3 M8f: `ProcurementOperation`, `None` for no such purchase.
    ProcurementOperation {
        found: Option<procurement::ProcurementOperationView>,
    },
    /// Doc 17h §3 M8f: `ProcurementPurchase`, `None` when the agent has no
    /// record on the listing.
    ProcurementPurchase {
        found: Option<procurement::AgentPurchaseView>,
    },
}
impl MarketCommandResult {
    /// Doc 17h §3 M8f: the `ProcurementListings` answer.
    #[must_use]
    pub fn into_procurement_listings(self) -> Option<procurement::ProcurementListingsPage> {
        match self {
            Self::ProcurementListings(page) => Some(page),
            _ => None,
        }
    }
    /// Doc 17h §3 M8f: the `ProcurementPurchase` answer.
    #[must_use]
    pub fn into_procurement_purchase(self) -> Option<Option<procurement::AgentPurchaseView>> {
        match self {
            Self::ProcurementPurchase { found } => Some(found),
            _ => None,
        }
    }
    /// Doc 17h §3 M8f: the `ProcurementOperation` answer.
    #[must_use]
    pub fn into_procurement_operation(
        self,
    ) -> Option<Option<procurement::ProcurementOperationView>> {
        match self {
            Self::ProcurementOperation { found } => Some(found),
            _ => None,
        }
    }
    /// The counter answer, or `None` if this answered another kind.
    #[must_use]
    pub const fn at_counter(&self) -> Option<bool> {
        match self {
            Self::AtCounter { here } => Some(*here),
            _ => None,
        }
    }
    #[must_use]
    pub fn into_listings(self) -> Option<ListingsPage> {
        match self {
            Self::Listings(page) => Some(page),
            _ => None,
        }
    }
    #[must_use]
    pub fn into_listing(self) -> Option<CodeLookup> {
        match self {
            Self::ListingByCode(found) => Some(found),
            _ => None,
        }
    }
    /// 17g C2g: the own-purchase answer (`Some(None)`: no own record), or
    /// `None` for another kind.
    #[must_use]
    pub fn into_own_purchase(self) -> Option<Option<OwnPurchaseView>> {
        match self {
            Self::OwnPurchase { found } => Some(found),
            _ => None,
        }
    }
    /// 17g C2g: the open purchases, or `None` for another kind.
    #[must_use]
    pub fn into_own_open(self) -> Option<Vec<OwnOpenView>> {
        match self {
            Self::OwnOpen { open } => Some(open),
            _ => None,
        }
    }
    /// 17g C2g: the live offers naming the actor, or `None` for another kind.
    #[must_use]
    pub fn into_resale_offers(self) -> Option<Vec<ResaleOfferView>> {
        match self {
            Self::ResaleOffers { offers } => Some(offers),
            _ => None,
        }
    }
    /// Doc 53 unit CL.23: every live offer naming the actor and whether there are more, or `None`
    /// for another kind.
    #[must_use]
    pub fn into_own_offers(self) -> Option<(Vec<OwnOfferView>, bool)> {
        match self {
            Self::OwnOffers { offers, more } => Some((offers, more)),
            _ => None,
        }
    }
    /// Doc 53 unit CL.23: the drafted renewal offers, or `None` for another kind.
    #[must_use]
    pub fn into_renewal_offers(self) -> Option<Vec<RenewalOfferView>> {
        match self {
            Self::RenewalOffers { offers } => Some(offers),
            _ => None,
        }
    }
    /// 17g C3a: the actor's own quotes, or `None` for another kind.
    #[must_use]
    pub fn into_own_quotes(self) -> Option<Vec<OwnQuoteRowView>> {
        match self {
            Self::OwnQuotes { quotes } => Some(quotes),
            _ => None,
        }
    }
}

/// The registered read. No public constructor: the market builds it when it
/// composes entitlements.
pub struct MarketCommandReader {
    families: Families,
    /// 17g C2g: the paid-resale families `ResaleOffers` reads, when the
    /// market composes paid resale (`Unavailable` otherwise).
    resale: Option<crate::mind_paid_resale::Families>,
    /// Doc 53 unit CL.23: the renewal families `RenewalOffers` reads, those that compose.
    renewals: RenewalFamilies,
    guard: EntitlementGuard,
    config: EntitlementConfig,
    /// Doc 44 MW.2: the Roll's writer, whose `sellable` the listing kinds ask.
    writer: EntitlementPurchaseWriter,
}
/// The renewal families of the two services, those that the market composes.
#[derive(Clone)]
pub(crate) struct RenewalFamilies {
    pub(crate) personal: Option<crate::mind_renewal::Families>,
    pub(crate) house: Option<crate::mind_house_renewal::Families>,
}

impl MarketCommandReader {
    /// TacSim's grant, computed from its own frozen manifest; the market's
    /// registration names exactly the same definition.
    pub fn request(
        reg: &mut Registrar<'_>,
        manifest: &DefinitionRef,
    ) -> Result<OwnerReadHandle<Self>, ModError> {
        reg.request_owner_read::<Self>(definition(manifest)?)
    }
}

pub(crate) fn descriptor(manifest: &DefinitionRef) -> Result<DefinitionDescriptor, ModError> {
    DefinitionDescriptor::new(
        DefinitionKind::new("owner_read").map_err(error)?,
        DefinitionId::new("mind_market_commands").map_err(error)?,
        // Doc 17h §3 M8f: 2 adds the GOD-only procurement kinds. Doc 44 MW.2:
        // 3 makes "current" ask the Roll whether the listing can still be sold. Doc 53 unit
        // CL.23: 4 adds the actor's own resale offers and the terms of their renewal offers.
        4,
        serde_json::json!({
            "format": 1,
            "listings_per_page": LISTINGS_PER_PAGE,
            "code_characters": CODE_CHARACTERS,
            "code_rows": CODE_ROWS,
            "scan_rows": SCAN_ROWS,
            "scans": SCANS,
            "seller": false,
            "account_ids": false,
            "digests": false,
            // Doc 17h §3 M8f: the GOD-only procurement kinds, which carry the
            // listed revision and rating to the tick and to no player.
            "procurement": {"caller": "god", "revision": true, "rating": true, "instrument": true},
            // Doc 44 MW.2: every listing kind leaves out a listing the Roll
            // says cannot be sold, asked in batches inside this read's budget.
            "sellable": {
                "owner": "roll",
                "batch": SELLABLE_BATCH,
                "subjects": SELLABLE_SUBJECTS,
                "reads": SELLABLE_READS,
            },
            "own_offers": {"licences": OWN_OFFER_LICENCES, "seller": false},
            "renewal_offers": {"operations": MAX_RENEWAL_OFFERS, "holder": "actor_or_read_for"},
            "manifest": manifest,
        }),
    )
    .map_err(error)
    .map(|d| d.with_references(vec![manifest.clone()]))
}
fn definition(manifest: &DefinitionRef) -> Result<DefinitionRef, ModError> {
    DefinitionRegistryBuilder::new()
        .register(
            OwnerId::new(crate::NS).map_err(error)?,
            descriptor(manifest)?,
        )
        .map_err(error)
}

/// Register the read beside the entitlement families (the market's own
/// `register`, only when entitlements are composed). Granted to TacSim.
/// 17g C2g: `resale` is the paid-resale families when the market composes
/// paid resale, so the market registers the read after them, and after the
/// renewals' (doc 53 unit CL.23).
pub(crate) fn register(
    reg: &mut Registrar<'_>,
    families: Families,
    resale: Option<crate::mind_paid_resale::Families>,
    renewals: RenewalFamilies,
    config: &EntitlementConfig,
    gate: Arc<dyn crate::VenueGate>,
) -> Result<(), ModError> {
    let declaration = descriptor(config.manifest())?;
    reg.definition_validator(
        DefinitionKind::new("owner_read").map_err(error)?,
        crate::lot::exact_validator(std::slice::from_ref(&declaration)),
    )?;
    let reference = reg.definition(declaration)?;
    let tacsim = OwnerId::new("tacsim").map_err(error)?;
    reg.owner_read_service(
        reference,
        BTreeSet::from([tacsim.clone()]),
        BTreeSet::from([tacsim]),
        MarketCommandReader {
            families,
            resale,
            renewals,
            guard: EntitlementGuard::new(config.clone(), gate)?,
            config: config.clone(),
            writer: config.writer(),
        },
    )
}

impl OwnerReadService for MarketCommandReader {
    type State = crate::MarketStore;
    type Request = MarketCommandRequest;
    type Output = MarketCommandResult;
    fn read(
        &self,
        _: &crate::MarketStore,
        ctx: &OwnerReadContext<'_>,
        request: MarketCommandRequest,
    ) -> Result<MarketCommandResult, OwnerReadError> {
        let lens = Lens {
            ctx,
            families: &self.families,
            resale: self.resale.as_ref(),
            renewals: &self.renewals,
            writer: &self.writer,
        };
        answer(
            &lens,
            Own {
                actor: ctx.actor(),
                now: ctx.world().now(),
            },
            || self.guard.current(ctx.world(), ctx.actor()).is_ok(),
            &self.config,
            request,
        )
    }
}

/// 17g C2g: whom the own kinds answer for (always the dispatching actor,
/// from core) and the world clock (UTC seconds) a resale offer's expiry is
/// read against.
#[derive(Clone, Copy, Debug)]
pub(crate) struct Own {
    pub(crate) actor: ObjId,
    pub(crate) now: i64,
}

/// The read's answer over `source`: `here` is the venue gate for the actor
/// (`EntitlementGuard::current`), and "current" is `current_policy` against
/// the deployment's `config` and then the Roll's answer that the listing can
/// still be sold (`ListingSource::sellable`; doc 44 MW.2). `read` calls this
/// with the owner lens; the
/// tests call it over an in-memory family, so the counter rule and the policy
/// filter they check are the registered read's own. 17g C2g: the own kinds
/// answer for `own.actor` only.
pub(crate) fn answer<'a>(
    source: &(impl ListingSource<'a> + OwnSource<'a>),
    own: Own,
    here: impl Fn() -> bool,
    config: &EntitlementConfig,
    request: MarketCommandRequest,
) -> Result<MarketCommandResult, OwnerReadError> {
    let current = |row: &EntitlementListingV1| current_policy(config, row).is_ok();
    match request.kind {
        ReadKind::OwnPurchase { code, org } => own_purchase(source, own.actor, &code, org)
            .map(|found| MarketCommandResult::OwnPurchase { found }),
        ReadKind::OwnOpen { org } => {
            own_open(source, own.actor, org).map(|open| MarketCommandResult::OwnOpen { open })
        }
        ReadKind::ResaleOffers { licence } => resale_offers(source, own, licence)
            .map(|offers| MarketCommandResult::ResaleOffers { offers }),
        ReadKind::OwnOffers => own_offers(source, own)
            .map(|(offers, more)| MarketCommandResult::OwnOffers { offers, more }),
        ReadKind::RenewalOffers { operations } => {
            if operations.len() > MAX_RENEWAL_OFFERS {
                return Err(OwnerReadError::Limit);
            }
            source
                .renewal_offers(&operations)
                .map(|offers| MarketCommandResult::RenewalOffers { offers })
        }
        ReadKind::OwnQuotes { org } => own_quotes(source, own.actor, org)
            .map(|quotes| MarketCommandResult::OwnQuotes { quotes }),
        ReadKind::AtCounter => Ok(MarketCommandResult::AtCounter { here: here() }),
        ReadKind::Listings { after } => {
            if !here() {
                return Err(OwnerReadError::Refused);
            }
            listings(source, after.map(|t| t.to_string()), SCANS, current)
                .map(MarketCommandResult::Listings)
        }
        ReadKind::ListingsAfter { code } => {
            if !here() {
                return Err(OwnerReadError::Refused);
            }
            listings_after(source, &code, current).map(MarketCommandResult::Listings)
        }
        ReadKind::ListingByCode { code } => {
            by_code(source, &code, current).map(MarketCommandResult::ListingByCode)
        }
        ReadKind::ProcurementListings { after } => {
            procurement::god(own.actor)?;
            procurement::listings(source, after, SCANS, current)
                .map(MarketCommandResult::ProcurementListings)
        }
        ReadKind::ProcurementPurchase {
            agent,
            listing,
            org,
        } => {
            procurement::god(own.actor)?;
            let (quotes, operations) = own_rows(source, agent, Some(org))?;
            Ok(MarketCommandResult::ProcurementPurchase {
                found: procurement::agent_purchase(&quotes, &operations, agent, listing),
            })
        }
        ReadKind::ProcurementOpen { agent, org } => {
            procurement::god(own.actor)?;
            own_open(source, agent, Some(org)).map(|open| MarketCommandResult::OwnOpen { open })
        }
        ReadKind::ProcurementOperation { operation } => {
            procurement::god(own.actor)?;
            procurement::operation(source, operation)
                .map(|found| MarketCommandResult::ProcurementOperation { found })
        }
    }
}

/// One bounded scan of the listing family: the rows in key order after
/// `after` and whether the family continues past them. Each row's key is its
/// own publication token (checked), so a row's code is its key's prefix.
pub(crate) trait ListingSource<'a> {
    fn scan(
        &self,
        after: Option<&str>,
        limit: usize,
    ) -> Result<(Vec<&'a EntitlementListingV1>, bool), OwnerReadError>;
    /// Doc 44 MW.2: whether each of `rows` can still be sold, by the Roll's
    /// own rows (`EntitlementPurchaseWriter::sellable`), in order. At most
    /// `SELLABLE_SUBJECTS` rows a call; each call costs at most
    /// `SELLABLE_READS` reads and each row `ListedSubject::rows` rows of the
    /// read's budget, which the caller has already taken (`Budget`).
    fn sellable(&self, rows: &[&'a EntitlementListingV1]) -> Result<Vec<bool>, OwnerReadError>;
}
struct Lens<'c, 'a> {
    ctx: &'c OwnerReadContext<'a>,
    families: &'c Families,
    resale: Option<&'c crate::mind_paid_resale::Families>,
    renewals: &'c RenewalFamilies,
    writer: &'c EntitlementPurchaseWriter,
}
impl Lens<'_, '_> {
    /// The drafted offers among `tokens` of one renewal service's `families`, whose holder is the
    /// actor or an organization they read for: the service's own test (`renewal_twin::service`).
    fn drafted<I: crate::renewal_twin::Issuer>(
        &self,
        families: Option<&crate::renewal_twin::families::Families<I>>,
        tokens: &[CommitToken],
    ) -> Result<Vec<RenewalOfferView>, OwnerReadError> {
        use crate::renewal_twin::records::OperationRow;
        use mush_roll::commerce::renewal_twin::{Binding, records::RenewalStateV1};
        let (Some(families), false) = (families, tokens.is_empty()) else {
            return Ok(Vec::new());
        };
        let rows = self.ctx.action_states(&families.operations, tokens)?;
        Ok(rows
            .into_iter()
            .flatten()
            .filter(|row| {
                let holder = row.binding().holder();
                let (world, actor) = (self.ctx.world(), self.ctx.actor());
                matches!(row.state(), RenewalStateV1::Drafted {})
                    && mush_roll::commerce::org_holder::reads_as(world, holder, actor).is_ok()
            })
            .map(|row| {
                let terms = crate::renewal_twin::service::offer_terms::<I>(row);
                RenewalOfferView {
                    operation: row.operation(),
                    price_minor: terms.price_minor,
                    term_seconds: terms.term_seconds,
                    expires_ic: terms.expires_ic,
                }
            })
            .collect())
    }
}
impl<'a> ListingSource<'a> for Lens<'_, 'a> {
    fn scan(
        &self,
        after: Option<&str>,
        limit: usize,
    ) -> Result<(Vec<&'a EntitlementListingV1>, bool), OwnerReadError> {
        let page = self
            .ctx
            .scan_action_state(self.families.listings(), after, limit)?;
        let mut rows = Vec::with_capacity(page.entries().len());
        for entry in page.entries() {
            if entry.encoded_key() != entry.value().publication().to_string() {
                return Err(OwnerReadError::Integrity);
            }
            rows.push(entry.value());
        }
        Ok((rows, page.next_after().is_some()))
    }
    fn sellable(&self, rows: &[&'a EntitlementListingV1]) -> Result<Vec<bool>, OwnerReadError> {
        if rows.is_empty() {
            return Ok(Vec::new());
        }
        let subjects: Vec<_> = rows.iter().map(|row| row.listed_subject()).collect();
        let answers = self.writer.sellable(self.ctx, &subjects)?;
        if answers.len() != rows.len() {
            return Err(OwnerReadError::Integrity);
        }
        Ok(answers.into_iter().map(Sellable::is_sellable).collect())
    }
}

/// 17g C2g: the point reads the own kinds make, each keyed by the actor or
/// by a token the actor's own index row names. `read` answers them through
/// the owner lens; the tests through in-memory rows.
pub(crate) trait OwnSource<'a> {
    /// The actor's own entitlement index row (`market_mind_entitlement_
    /// actors`, keyed by the actor).
    fn actor_row(&self, actor: ObjId) -> Result<Option<&'a EntitlementActorIndex>, OwnerReadError>;
    /// M8c S1: an organisation's index row (keyed `org/{org:020}`), read
    /// only after `acts_for` passed.
    fn org_row(
        &self,
        org: mush_org::OrgId,
    ) -> Result<Option<&'a EntitlementActorIndex>, OwnerReadError>;
    /// M8c S1: whether `actor` acts for `org` now (`org_holder::acts_for`,
    /// the root scope): `Refused` when not, so a foreign organisation reads
    /// like one with no rows.
    fn acts_for(&self, org: mush_org::OrgId, actor: ObjId) -> Result<(), OwnerReadError>;
    /// The quote rows `tokens` name, in order (one batched read).
    fn quotes(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a EntitlementQuoteV1>>, OwnerReadError>;
    /// The purchase rows `tokens` name, in order (one batched read).
    fn operations(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a EntitlementPurchaseV1>>, OwnerReadError>;
    /// The actor's own `(buyer, licence)` resale offer index row.
    fn buyer_offers(
        &self,
        buyer: ObjId,
        licence: LicenceId,
    ) -> Result<Option<&'a ResaleBuyerOffers>, OwnerReadError>;
    /// Doc 53 unit CL.23: the buyer's index rows by license, at most `limit` of them past the
    /// license `after`, and whether there are more. One read of `limit` + 1 rows.
    fn offers_to(
        &self,
        buyer: ObjId,
        after: Option<LicenceId>,
        limit: usize,
    ) -> Result<(Vec<&'a ResaleBuyerOffers>, bool), OwnerReadError>;
    /// Doc 53 unit CL.23: the terms of the drafted offers among `operations` that are the actor's to
    /// pay (one batched read for each service).
    fn renewal_offers(
        &self,
        operations: &[RenewalRef],
    ) -> Result<Vec<RenewalOfferView>, OwnerReadError>;
    /// The seller offer rows `tokens` name, in order (one batched read).
    fn resale_offers(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a MindPaidResaleOffer>>, OwnerReadError>;
    /// The acceptance step for `licence` by the provider's own claim test
    /// (Roll's `resale_step`), asked only once an offer naming the actor on
    /// it was found.
    fn resale_step(&self, licence: LicenceId) -> Result<ResaleKind, OwnerReadError>;
}
impl<'a> OwnSource<'a> for Lens<'_, 'a> {
    fn actor_row(&self, actor: ObjId) -> Result<Option<&'a EntitlementActorIndex>, OwnerReadError> {
        self.ctx.action_state(
            self.families.actors(),
            &crate::mind_entitlement::BuyerKey::Character(actor),
        )
    }
    fn org_row(
        &self,
        org: mush_org::OrgId,
    ) -> Result<Option<&'a EntitlementActorIndex>, OwnerReadError> {
        self.ctx.action_state(
            self.families.actors(),
            &crate::mind_entitlement::BuyerKey::Organization(org),
        )
    }
    fn acts_for(&self, org: mush_org::OrgId, actor: ObjId) -> Result<(), OwnerReadError> {
        // Doc 17h §3 M8f (the P2a ruling): a read, so a limited grant reads.
        use mush_roll::commerce::org_holder::{OrgActorError, reads_for};
        reads_for(self.ctx.world(), org, actor).map_err(|e| match e {
            OrgActorError::Unavailable => OwnerReadError::Unavailable,
            OrgActorError::NotForOrg => OwnerReadError::Refused,
        })
    }
    fn quotes(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a EntitlementQuoteV1>>, OwnerReadError> {
        if tokens.is_empty() {
            return Ok(Vec::new());
        }
        self.ctx.action_states(self.families.quotes(), tokens)
    }
    fn operations(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a EntitlementPurchaseV1>>, OwnerReadError> {
        if tokens.is_empty() {
            return Ok(Vec::new());
        }
        self.ctx.action_states(self.families.operations(), tokens)
    }
    fn buyer_offers(
        &self,
        buyer: ObjId,
        licence: LicenceId,
    ) -> Result<Option<&'a ResaleBuyerOffers>, OwnerReadError> {
        let resale = self.resale.ok_or(OwnerReadError::Unavailable)?;
        self.ctx
            .action_state(resale.buyer_offers(), &(buyer, licence))
    }
    fn offers_to(
        &self,
        buyer: ObjId,
        after: Option<LicenceId>,
        limit: usize,
    ) -> Result<(Vec<&'a ResaleBuyerOffers>, bool), OwnerReadError> {
        let resale = self.resale.ok_or(OwnerReadError::Unavailable)?;
        let theirs = ResaleBuyerOffers::prefix_of(buyer);
        let after = after.map_or_else(
            || theirs.clone(),
            |licence| ResaleBuyerOffers::key_for(buyer, licence),
        );
        let page = self.ctx.scan_action_state(
            resale.buyer_offers(),
            Some(&after),
            limit.saturating_add(1),
        )?;
        let mut rows: Vec<&'a ResaleBuyerOffers> = page
            .entries()
            .iter()
            .take_while(|entry| entry.encoded_key().starts_with(&theirs))
            .map(|entry| entry.value())
            .collect();
        let more = rows.len() > limit;
        rows.truncate(limit);
        Ok((rows, more))
    }
    fn renewal_offers(
        &self,
        operations: &[RenewalRef],
    ) -> Result<Vec<RenewalOfferView>, OwnerReadError> {
        let of = |house: bool| -> Vec<CommitToken> {
            let theirs = operations.iter().filter(|renewal| renewal.house == house);
            theirs.map(|renewal| renewal.operation).collect()
        };
        let mut offers = self.drafted(self.renewals.personal.as_ref(), &of(false))?;
        offers.extend(self.drafted(self.renewals.house.as_ref(), &of(true))?);
        Ok(offers)
    }
    fn resale_offers(
        &self,
        tokens: &[CommitToken],
    ) -> Result<Vec<Option<&'a MindPaidResaleOffer>>, OwnerReadError> {
        let resale = self.resale.ok_or(OwnerReadError::Unavailable)?;
        if tokens.is_empty() {
            return Ok(Vec::new());
        }
        self.ctx.action_states(resale.offers(), tokens)
    }
    fn resale_step(&self, licence: LicenceId) -> Result<ResaleKind, OwnerReadError> {
        use mush_roll::commerce::paid_resale::reader::{ResaleStep, resale_step};
        match resale_step(self.ctx.world(), licence) {
            Ok(ResaleStep::Accept) => Ok(ResaleKind::Accept),
            Ok(ResaleStep::Fund) => Ok(ResaleKind::Fund),
            Err(_) => Err(OwnerReadError::Unavailable),
        }
    }
}

/// The listing code of a listing token: its first `CODE_CHARACTERS`
/// characters, as `PublicListingView::code` prints it.
fn code_of(listing: CommitToken) -> String {
    listing.to_string().chars().take(CODE_CHARACTERS).collect()
}

/// The actor's own quotes and funded purchases.
type OwnRows<'a> = (Vec<&'a EntitlementQuoteV1>, Vec<&'a EntitlementPurchaseV1>);

/// The actor's own quotes and funded purchases from its index row, each row
/// checked against the index (its own token, this buyer, a funded phase).
/// M8c B3: the row is keyed by the acting character and holds its records
/// for itself and for every organisation it acted for; `org` picks one
/// holder (`Holder::organization`), so a personal step never meets an
/// organisation's record nor the reverse.
fn own_rows<'a>(
    source: &impl OwnSource<'a>,
    actor: ObjId,
    org: Option<mush_org::OrgId>,
) -> Result<OwnRows<'a>, OwnerReadError> {
    // M8c S1: a character's own row, or (for `org=`) the organisation's row,
    // which any character acting for it now reads, whoever quoted.
    let key = match org {
        None => crate::mind_entitlement::BuyerKey::Character(actor),
        Some(org) => {
            source.acts_for(org, actor)?;
            crate::mind_entitlement::BuyerKey::Organization(org)
        }
    };
    let row = match org {
        None => source.actor_row(actor)?,
        Some(org) => source.org_row(org)?,
    };
    let Some(row) = row else {
        return Ok((Vec::new(), Vec::new()));
    };
    if row.buyer() != key
        || row.quotes().len() > crate::mind_entitlement::MAX_BUYER_QUOTES
        || row.operations().len() > crate::mind_entitlement::MAX_BUYER_PURCHASES
    {
        return Err(OwnerReadError::Integrity);
    }
    let quote_tokens: Vec<CommitToken> = row.quotes().iter().copied().collect();
    let operation_tokens: Vec<CommitToken> = row.operations().iter().copied().collect();
    let mut quotes = Vec::with_capacity(quote_tokens.len());
    for (token, quote) in quote_tokens.iter().zip(source.quotes(&quote_tokens)?) {
        let quote = quote.ok_or(OwnerReadError::Integrity)?;
        if quote.publication() != *token
            || crate::mind_entitlement::BuyerKey::of(quote.buyer()) != key
        {
            return Err(OwnerReadError::Integrity);
        }
        quotes.push(quote);
    }
    let mut operations = Vec::with_capacity(operation_tokens.len());
    for (token, operation) in operation_tokens
        .iter()
        .zip(source.operations(&operation_tokens)?)
    {
        let operation = operation.ok_or(OwnerReadError::Integrity)?;
        if operation.operation() != *token
            || crate::mind_entitlement::BuyerKey::of(operation.quote_row().buyer()) != key
            || operation.phase() != (PurchasePhase::Funded {})
        {
            return Err(OwnerReadError::Integrity);
        }
        operations.push(operation);
    }
    Ok((quotes, operations))
}

/// 17g C2g: `OwnPurchase { code }` (module doc). Only the actor's own index
/// is read; `by_code` never is. The code's listing is the one whose token
/// starts with it among the actor's own records; two of the actor's own
/// listings sharing the 8 characters are `Refused` (the command then reads
/// as having no record), as is a malformed code.
pub(crate) fn own_purchase<'a>(
    source: &impl OwnSource<'a>,
    actor: ObjId,
    code: &str,
    org: Option<mush_org::OrgId>,
) -> Result<Option<OwnPurchaseView>, OwnerReadError> {
    if !is_code(code) {
        return Err(OwnerReadError::Refused);
    }
    let (quotes, operations) = own_rows(source, actor, org)?;
    let matches = |listing: CommitToken| listing.to_string().starts_with(code);
    let quotes: Vec<_> = quotes
        .into_iter()
        .filter(|q| matches(q.listing()))
        .collect();
    let operations: Vec<_> = operations
        .into_iter()
        .filter(|p| matches(p.quote_row().listing()))
        .collect();
    let listings: BTreeSet<CommitToken> = quotes
        .iter()
        .map(|q| q.listing())
        .chain(operations.iter().map(|p| p.quote_row().listing()))
        .collect();
    if listings.len() > 1 {
        return Err(OwnerReadError::Refused);
    }
    // The quote a Fund pays is the actor's OWN (M8f round 2): on an
    // organisation's row another member's newer quote is that member's to
    // fund, and the provider refuses the Fund of a quote the actor did not
    // make.
    let newest = quotes
        .iter()
        .filter(|q| q.buyer().acting_character() == actor)
        .max_by_key(|q| (q.quoted_at_utc(), q.publication()));
    let earliest = operations
        .iter()
        .min_by_key(|p| (p.quote_row().quoted_at_utc(), p.operation()));
    // `OwnPurchaseView::latest`: a quote ranks after a purchase quoted in
    // the same second (`1` over `0`).
    let latest = quotes
        .iter()
        .map(|q| ((q.quoted_at_utc(), 1_u8), q.publication()))
        .chain(
            operations
                .iter()
                .map(|p| ((p.quote_row().quoted_at_utc(), 0_u8), p.operation())),
        )
        .max();
    let (protocol, latest) = match (newest, earliest, latest) {
        (Some(quote), _, Some((_, latest))) => (quote.protocol(), latest),
        (None, Some(operation), Some((_, latest))) => (operation.quote_row().protocol(), latest),
        _ => return Ok(None),
    };
    Ok(Some(OwnPurchaseView {
        code: code.to_owned(),
        protocol: Protocol::of(protocol),
        quote: newest.map(|q| OwnQuoteView {
            quote: q.publication(),
            price_minor: q.price_minor(),
            expires_at_utc: q.expires_at_utc(),
        }),
        funded: earliest.map(|p| p.operation()),
        latest,
    }))
}

/// 17g C2g: `OwnOpen` (module doc): every funded purchase on the actor's
/// own index row, current listing or not.
pub(crate) fn own_open<'a>(
    source: &impl OwnSource<'a>,
    actor: ObjId,
    org: Option<mush_org::OrgId>,
) -> Result<Vec<OwnOpenView>, OwnerReadError> {
    let (_, operations) = own_rows(source, actor, org)?;
    Ok(operations
        .into_iter()
        .map(|p| OwnOpenView {
            operation: p.operation(),
            code: code_of(p.quote_row().listing()),
            protocol: Protocol::of(p.quote_row().protocol()),
        })
        .collect())
}

/// 17g C3a: `OwnQuotes` (module doc): every quote on the actor's own index
/// row, live or expired, newest first by `quoted_at_utc` then token, each
/// with its listing's code. `own_rows` bounds them to `MAX_BUYER_QUOTES`.
/// Doc 53 unit CL.23: on an organization's row another member's quote is
/// theirs to fund (`own_purchase`), so it is not listed.
pub(crate) fn own_quotes<'a>(
    source: &impl OwnSource<'a>,
    actor: ObjId,
    org: Option<mush_org::OrgId>,
) -> Result<Vec<OwnQuoteRowView>, OwnerReadError> {
    let (mut quotes, _) = own_rows(source, actor, org)?;
    quotes.retain(|q| q.buyer().acting_character() == actor);
    quotes.sort_by_key(|q| std::cmp::Reverse((q.quoted_at_utc(), q.publication())));
    Ok(quotes
        .into_iter()
        .map(|q| OwnQuoteRowView {
            code: code_of(q.listing()),
            price_minor: q.price_minor(),
            expires_at_utc: q.expires_at_utc(),
        })
        .collect())
}

/// 17g C2g: `ResaleOffers { licence }` (module doc): the actor's own
/// `(buyer, licence)` index row and the offer rows it names, each checked to
/// name this buyer and licence; an offer at or past its expiry at `own.now`
/// is left out. The step is asked of Roll only when a live offer exists.
pub(crate) fn resale_offers<'a>(
    source: &impl OwnSource<'a>,
    own: Own,
    licence: LicenceId,
) -> Result<Vec<ResaleOfferView>, OwnerReadError> {
    let Some(row) = source.buyer_offers(own.actor, licence)? else {
        return Ok(Vec::new());
    };
    if row.licence() != licence {
        return Err(OwnerReadError::Integrity);
    }
    let live = live_offers(source, own, row)?;
    if live.is_empty() {
        return Ok(Vec::new());
    }
    let step = source.resale_step(licence)?;
    Ok(live
        .into_iter()
        .map(|(offer, price_minor, expires_at_utc)| ResaleOfferView {
            offer,
            price_minor,
            expires_at_utc,
            step,
        })
        .collect())
}

/// Doc 53 unit CL.23: `OwnOffers` (module doc): the actor's own index rows and
/// the offers that they name, with the checks of `resale_offers`. The Roll is
/// not asked for the step, which only an acceptance needs. A row outlives its
/// offers (`index::plan_offer` alone prunes them), so only one with a live
/// offer counts toward the limit, and the read goes on past the others while
/// its `Budget` lasts.
pub(crate) fn own_offers<'a>(
    source: &impl OwnSource<'a>,
    own: Own,
) -> Result<(Vec<OwnOfferView>, bool), OwnerReadError> {
    let mut budget = Budget::new();
    let mut offers = Vec::new();
    let mut licences = 0_usize;
    let mut after = None;
    while budget.spend(1, OWN_OFFER_LICENCES + 1) {
        let (rows, more) = source.offers_to(own.actor, after, OWN_OFFER_LICENCES)?;
        for row in rows {
            after = Some(row.licence());
            if !budget.spend(1, row.offers().len()) {
                return Ok((offers, true));
            }
            let live = live_offers(source, own, row)?;
            if live.is_empty() {
                continue;
            }
            if licences == OWN_OFFER_LICENCES {
                return Ok((offers, true));
            }
            licences = licences.saturating_add(1);
            offers.extend(
                live.into_iter()
                    .map(|(_, price_minor, expires_at_utc)| OwnOfferView {
                        licence: row.licence(),
                        price_minor,
                        expires_at_utc,
                    }),
            );
        }
        if !more {
            return Ok((offers, false));
        }
    }
    Ok((offers, true))
}

/// The offers that `row` names and that have not expired: token, price and expiry.
fn live_offers<'a>(
    source: &impl OwnSource<'a>,
    own: Own,
    row: &ResaleBuyerOffers,
) -> Result<Vec<(CommitToken, i64, i64)>, OwnerReadError> {
    if row.buyer() != own.actor {
        return Err(OwnerReadError::Integrity);
    }
    let licence = row.licence();
    let tokens: Vec<CommitToken> = row.offers().iter().copied().collect();
    let mut live = Vec::new();
    for (token, offer) in tokens.iter().zip(source.resale_offers(&tokens)?) {
        let offer = offer.ok_or(OwnerReadError::Integrity)?;
        if offer.operation() != *token
            || offer.terms().buyer != own.actor
            || offer.binding().licence() != licence
        {
            return Err(OwnerReadError::Integrity);
        }
        if own.now < offer.terms().expires_at_utc {
            live.push((
                offer.operation(),
                offer.terms().price.minor(),
                offer.terms().expires_at_utc,
            ));
        }
    }
    Ok(live)
}

fn view(row: &EntitlementListingV1) -> Result<PublicListingView, OwnerReadError> {
    row.command_view().map_err(|_| OwnerReadError::Integrity)
}

/// The current listings after the key `after`, in key order: up to
/// `per_page` rows that pass `current` (the policy) and that the Roll says
/// can still be sold, scanning at most `scans` pages of `SCAN_ROWS`, and
/// where the next page starts. The cursor is the last row's token when a
/// further current listing was seen. When the scan budget ends before the
/// family does, it is the last key scanned, current or not, so a long run of
/// listings that are no longer current never ends the listings early or
/// hides the ones after it (reviewer F4): the page may then be short, or
/// empty, and still go on.
///
/// Doc 44 MW.2: the Roll is asked in batches (`ListingSource::sellable`),
/// only about rows the policy still admits, and every scan and every row
/// asked about is taken from `budget` first. When what is left cannot pay for
/// the next scan or the next row, the page ends there with the last row it
/// decided as its cursor, exactly as when the scan budget ends, so the read
/// never asks core for more than core allows.
pub(crate) fn page<'a>(
    source: &impl ListingSource<'a>,
    after: Option<String>,
    scans: usize,
    budget: &mut Budget,
    per_page: usize,
    current: impl Fn(&EntitlementListingV1) -> bool,
) -> Result<(Vec<&'a EntitlementListingV1>, Option<CommitToken>), OwnerReadError> {
    let mut cursor = after;
    let mut last: Option<CommitToken> = None;
    let mut rows: Vec<&'a EntitlementListingV1> = Vec::new();
    for _ in 0..scans {
        if !budget.spend(1, SCAN_ROWS) {
            return Ok((rows, last));
        }
        let (scanned, more) = source.scan(cursor.as_deref(), SCAN_ROWS)?;
        let mut index = 0;
        while index < scanned.len() {
            // Enough to fill the page and see one listing past it, never
            // fewer than `SELLABLE_BATCH` nor more than the Roll answers.
            let want = per_page
                .saturating_add(1)
                .saturating_sub(rows.len())
                .clamp(SELLABLE_BATCH, SELLABLE_SUBJECTS);
            let mut batch: Vec<&'a EntitlementListingV1> = Vec::new();
            let mut end = index;
            let mut starved = false;
            while let Some(row) = scanned.get(end) {
                if batch.len() == want {
                    break;
                }
                if current(row) {
                    let reads = if batch.is_empty() { SELLABLE_READS } else { 0 };
                    if !budget.spend(reads, row.listed_subject().rows()) {
                        starved = true;
                        break;
                    }
                    batch.push(row);
                }
                end = end.saturating_add(1);
            }
            let answers = source.sellable(&batch)?;
            if answers.len() != batch.len() {
                return Err(OwnerReadError::Integrity);
            }
            for (row, sellable) in batch.iter().zip(answers) {
                if !sellable {
                    continue;
                }
                if rows.len() == per_page {
                    let next = rows.last().map(|r| r.publication());
                    return Ok((rows, next));
                }
                rows.push(row);
            }
            if starved {
                // The budget ended inside this scan: go on after the last
                // listing decided (its key is its own token).
                let decided = scanned
                    .get(..end)
                    .and_then(<[_]>::last)
                    .map(|row| row.publication());
                return Ok((rows, decided.or(last)));
            }
            index = end;
        }
        if !more {
            return Ok((rows, None));
        }
        match scanned.last() {
            Some(row) => {
                last = Some(row.publication());
                cursor = Some(row.publication().to_string());
            }
            None => return Ok((rows, None)),
        }
    }
    // The budget ended with the family going on: continue after the last
    // listing scanned (its key is its own token, `Lens::scan` checks).
    Ok((rows, last))
}

/// `Listings`: one `page` of `LISTINGS_PER_PAGE` views on a whole budget.
pub(crate) fn listings<'a>(
    source: &impl ListingSource<'a>,
    after: Option<String>,
    scans: usize,
    current: impl Fn(&EntitlementListingV1) -> bool,
) -> Result<ListingsPage, OwnerReadError> {
    listings_within(source, after, scans, &mut Budget::new(), current)
}
fn listings_within<'a>(
    source: &impl ListingSource<'a>,
    after: Option<String>,
    scans: usize,
    budget: &mut Budget,
    current: impl Fn(&EntitlementListingV1) -> bool,
) -> Result<ListingsPage, OwnerReadError> {
    let (rows, next) = page(source, after, scans, budget, LISTINGS_PER_PAGE, current)?;
    Ok(ListingsPage {
        rows: rows.into_iter().map(view).collect::<Result<_, _>>()?,
        next,
    })
}

/// `ListingsAfter`: the first listing whose token starts with `code`, current
/// or not, from one scan of `CODE_ROWS` rows after the code (none is
/// `Refused`), then `listings` after it with the budget that is left.
pub(crate) fn listings_after<'a>(
    source: &impl ListingSource<'a>,
    code: &str,
    current: impl Fn(&EntitlementListingV1) -> bool,
) -> Result<ListingsPage, OwnerReadError> {
    if !is_code(code) {
        return Err(OwnerReadError::Refused);
    }
    // The cursor's own scan comes out of the same budget as the page.
    let mut budget = Budget::new();
    if !budget.spend(1, CODE_ROWS) {
        return Err(OwnerReadError::Limit);
    }
    let (scanned, _) = source.scan(Some(code), CODE_ROWS)?;
    let start = scanned
        .into_iter()
        .map(|row| row.publication().to_string())
        .find(|key| key.starts_with(code))
        .ok_or(OwnerReadError::Refused)?;
    listings_within(source, Some(start), SCANS - 1, &mut budget, current)
}

/// Whether `code` is a listing code: exactly `CODE_CHARACTERS` characters of
/// a token's text (lowercase `0-9a-f`).
#[must_use]
pub fn is_code(code: &str) -> bool {
    code.len() == CODE_CHARACTERS
        && code
            .bytes()
            .all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}

/// The current listing whose token starts with `code`, from one scan of
/// `CODE_ROWS` rows after the code.
///
/// 17g C2e (C2e plan §2.1 item 4a, review FE-F13): only CURRENT rows count
/// toward ambiguity. Within the one scan, one current row beside any rows
/// that are no longer current resolves to the current row; two current rows
/// are `Ambiguous`; no current row (a stale exact match included) is
/// `Refused`, the not-found answer; a listing the Roll says cannot be sold
/// any more (withdrawn, recalled, lapsed, moved; doc 44 MW.2) is not current
/// either. `CODE_ROWS` stays 2 because it is in the
/// read's descriptor (widening it would version the definition), so a
/// current listing that sits beyond two stale rows sharing its prefix is
/// still not found: a stated residual, since stale rows exist only after a
/// policy change.
///
/// A `One` is never a guess (the C2e fix round, reviewer correctness/F1):
/// when both scanned rows share the code, one of them current, and the
/// family goes on, a further current row with the code could sit just past
/// the window (stale, current, current), and the current row in the window
/// is then not the only one. Keys sharing a prefix are adjacent in key
/// order, so one probe of the single row after the window decides it: a row
/// that shares the code makes the answer `Ambiguous` (current or not, since
/// past it the read cannot see), any other row or none leaves the `One`
/// proven. The probe is one more scan of one row, only in that case; the
/// window itself stays `CODE_ROWS`.
pub(crate) fn by_code<'a>(
    source: &impl ListingSource<'a>,
    code: &str,
    current: impl Fn(&EntitlementListingV1) -> bool,
) -> Result<CodeLookup, OwnerReadError> {
    if !is_code(code) {
        return Err(OwnerReadError::Refused);
    }
    let shares = |row: &EntitlementListingV1| row.publication().to_string().starts_with(code);
    let (scanned, more) = source.scan(Some(code), CODE_ROWS)?;
    let saturated = more && scanned.len() == CODE_ROWS && scanned.iter().all(|row| shares(row));
    let last = scanned.last().map(|row| row.publication().to_string());
    // Doc 44 MW.2: current is the policy and then the Roll's answer, asked
    // once about the (at most `CODE_ROWS`) rows the policy still admits.
    let admitted: Vec<_> = scanned
        .into_iter()
        .filter(|row| shares(row) && current(row))
        .collect();
    let answers = source.sellable(&admitted)?;
    if answers.len() != admitted.len() {
        return Err(OwnerReadError::Integrity);
    }
    let matching: Vec<_> = admitted
        .into_iter()
        .zip(answers)
        .filter_map(|(row, sellable)| sellable.then_some(row))
        .collect();
    match matching.as_slice() {
        [] => Err(OwnerReadError::Refused),
        [row] => {
            if saturated {
                let (next, _) = source.scan(last.as_deref(), 1)?;
                if next.first().is_some_and(|row| shares(row)) {
                    return Ok(CodeLookup::Ambiguous);
                }
            }
            view(row).map(CodeLookup::One)
        }
        _ => Ok(CodeLookup::Ambiguous),
    }
}

#[path = "mind_commands/procurement.rs"]
pub mod procurement;

#[cfg(test)]
#[path = "mind_commands/tests.rs"]
mod tests;
