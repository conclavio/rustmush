//! **Buyer-as-issuer quotes and the purchase contract** (E6c, B6; §5.2, DL-11/G8,
//! D-E6-13, answer 11).
//!
//! ## The flow, and which authority each step uses
//!
//! | step | verb | authority |
//! |---|---|---|
//! | quote | `+market/quote <listing>[=<qty>]` | none — a quote is a **price**, and it reserves nothing |
//! | draft + offer | `+market/accept <quote>` | the **buyer is the issuer** (E4b2's only-the-issuer-offers rule): `offer_contract` runs with the buyer as actor |
//! | escrow | (the same call) | the buyer's **own** `accept_contract`, which places their consideration hold under their own account's debit authority |
//! | vendor accept | (the same call) | `accept_contract_as` under E6b's wiring-frozen `with_party_caps` table — which grants **no money authority whatever**: the escrow still posts under the vendor account's own debit authority and still refuses on `InsufficientAvailable`, which is exactly why "a maker that runs out stops quoting" needs no code (M19, D-E6-15) |
//! | activate | (the same call) | the last acceptance activates; **this is where `quantity` decrements** — the single serialization point (OPEN 4) |
//! | settle | the economy's own sweep/observer | `ContractAuth` |
//! | deliver | the wiring-frozen [`DeliveryProvider`](crate::DeliveryProvider) table | the provider's own, at settlement |
//!
//! **E6c adds no settlement machinery at all**: `TitleTransfer` is an ordinary E4b2
//! deliverable the settlement already executes, and everything else is delivered by a
//! registered provider through the economy's existing seams.
//!
//! ## What a quote does and does not do (OPEN 4)
//!
//! It records a price, a quantity, an expiry **on a declared clock**, every declared
//! revision it was priced against, and the recorded availability outcome when the
//! entry demanded one. It **reserves nothing**: 08i §4 rule 1's exemption explicitly
//! does not cover reservations or mechanical offers, and doc 10 T4 keeps E4 `Hold`s
//! money-only, so E6c ships no reservation family and no new `Hold` field. The
//! listing's `quantity` decrements at contract **activation** and nowhere else, so a
//! quote against a listing that sold out first refuses at `+market/accept` with the
//! same deterministic refusal a stale quote gets, and nothing is charged.

use mush_core::{Ctx, ObjId, World};
use mush_economy::{
    AcceptOutcome, Amount, ConsiderationSpec, ContractId, ContractRoles, ContractSpec,
    ContractState, Deliverable, EconomicClock, EconomicDeadline, EconomicVisibility, EconomyStore,
    EvidenceKind, Expiry, InstrumentId, OutcomeTerms, PayoutShare, Share, TypedCondition,
};
use mush_inventory::Reads;
use mush_org::PrincipalId;
use smol_str::SmolStr;

use crate::api::{
    MarketError, NO_SUCH_LISTING, NO_SUCH_QUOTE, NO_SUCH_VENDOR, may_view_listing,
    principal_account,
};
use crate::ids::{ListingId, QuoteId};
use crate::module::{CapacityReadError, CapacityRefusal};
use crate::record::{
    AvailabilityRule, Listing, LotCommodity, LotEndpoint, LotMatter, MAX_OPEN_QUOTES_PER_BUYER,
    MAX_QUOTES, MAX_TRADE_ROWS, ObservedRevisions, PaidKind, PaidLot, Quote, Representation,
    Settlement, Supply, Vendor, declared_hash,
};
// Doc 18 cut IC10's lot sell arm (`sell_into_bid`, `restage_deliver`) lives below the
// object arm (`sell`), beside the settlement ear it feeds.
use crate::store::{MarketStore, del_quote, persist_meta, put_listing, put_quote};

/// A quote's expiry for an in-person session, in seconds (08f §9, `QUOTE_TTL_LIVE`).
pub const QUOTE_TTL_LIVE: i64 = 3_600;
/// A quote's expiry for an asynchronous offer, in seconds (`QUOTE_TTL_REMOTE`).
pub const QUOTE_TTL_REMOTE: i64 = 24 * 3_600;
/// How many **lapsed** quotes one `+market/quote` clears as it counts its buyer's own
/// (E6b independent verify fold, D4: a lapsed quote must never wedge its holder).
pub const MAX_LAPSED_SWEEP_PER_CALL: usize = 32;

/// How long a purchase contract stands before its deadline lapses.
pub const DEAL_WINDOW_SECS: i64 = 24 * 3_600;

/// **How long a Draw sale's contract stands** (doc 18 cut IC7, L2), in **real** seconds.
///
/// A Draw sale settles only on proof its goods moved (the `market.lot.drawn` fact); one
/// whose Draw is refused at prepare never sees that proof and expires with a refund at
/// this window, with no page. Short enough that a refused Draw locks the buyer's cash
/// for at most an hour (an IC day at rate 24), long enough for IC11's twelve-fire
/// re-stage. Hold-backed and every other sale keep [`DEAL_WINDOW_SECS`].
pub const DRAW_WINDOW_SECS: i64 = 3_600;

/// **The Draw cutoff's margin** (doc 18 cut IC7, L2, F1), in **real** seconds: no Draw is
/// offered — and so none is prepared, the driver projecting immediately before it
/// prepares — in the last `DRAW_SETTLE_MARGIN_SECS` of the window (`PaidLot::draw_by` =
/// accept + 3,000 s).
///
/// Why it exists: readiness is evaluated before expiry, but `Before` is false after the
/// deadline, so a Draw landing in the window's last seconds would be mirrored too late,
/// the contract would expire and refund while the goods had moved, and the listing would
/// be restored over goods that left. The arithmetic: a Draw lands no later than
/// `draw_by` = deadline − 600 s; the market sweep's mirror arm visits every undrawn Draw
/// within `ceil(N / MAX_DRAWS_MIRRORED_PER_FIRE)` market sweeps of 60 s (its cursor
/// resumes at the last quote visited, so a lap is never one fire longer), and the
/// economy sweeps every 30 s; so the fact is true before the deadline while
/// `N ≤ 64 × 9 = 576` undrawn Draw quotes stand (at least 72 buyers at the per-buyer cap
/// of 8): mirrored within 9 × 60 = 540 s, settled by the next economy sweep, 570 s in
/// all. The economy's own budget (`MAX_CONTRACTS_PER_SWEEP`, 64 contracts per 30 s
/// fire, `mush-economy/src/sweep.rs`) counts only contracts with a step due — ready to
/// settle or lapsed, never an `Active` contract still waiting — and it clears twice the
/// mirror's 64 per 60 s, so the bound holds while the economy's other due work leaves
/// it room. Past either, `release_quote`'s no-relist guard and its page are the
/// backstop.
pub const DRAW_SETTLE_MARGIN_SECS: i64 = 600;

/// Doc 18 cut IC7 (lead note 2e): a governed endpoint takes goods only from its own
/// port's counters.
pub const PORT_ONLY_ENDPOINT: &str = "That endpoint takes goods only from its port's own counters, so the sale was not made. \
     Nothing was charged.";

/// Doc 18 cut IC7: the capacity pre-check could not read a pool it needs — refused,
/// never read as zero.
pub const CAPACITY_UNREADABLE: &str = "That endpoint's load cannot be read right now, so the sale was not made. Nothing was \
     charged.";

/// Doc 18 cut IC8 (lead ruling L14): `+market/quote` and `+market/accept` on a standing
/// bid (`Supply::Wanted`) — refused before any write. Selling into a bid is cut IC10's.
pub const WANTED_IS_A_BID: &str =
    "That listing is a bid: its house buys that good and sells none. Nothing was charged.";

/// Doc 18 cut IC7: a re-stage asked for after the Draw cutoff.
pub const DRAW_TOO_LATE: &str =
    "It is too late to ask for those goods again. The deal lapses and your payment comes back.";

/// The goods leg cannot be honoured: E6c's undeliverable line, byte for byte, now shared
/// by the delivery pre-check, the Draw's source and fact-namespace pre-check, and a
/// re-stage the action layer would not take.
const UNDELIVERABLE: &str = "That cannot be delivered to you right now, so the sale was not made. \
                             Nothing was charged.";

/// The most `+market/sell` offers one seller may have standing against one vendor
/// (independent verify fold, M9).
///
/// The per-buyer quote cap's shape, on the other side of the counter: the vendor
/// escrows first, so every standing offer pins some of its available balance for
/// [`DEAL_WINDOW_SECS`], and without a cap the ceiling was the economy's
/// `MAX_OPEN_CONTRACTS_PER_ISSUER` — sixteen escrows against one shop, at no cost to
/// the offerer.
pub const MAX_OPEN_SELLS_PER_VENDOR: usize = 4;

/// The most sales into bids that one seller may have open with one buyer.
///
/// A hold sells good by good, and one house of a port buys up to twelve goods of a mixed hold, so
/// this is not the four of [`MAX_OPEN_SELLS_PER_VENDOR`], which bounds offers that pin a vendor's
/// money for a day. A sale into a bid pins it only until the goods are in and the sweeps have
/// settled it, about two minutes, and for [`DRAW_WINDOW_SECS`] at the most. What it protects is the
/// buyer: each open sale takes one of the holds of its account
/// (`mush_economy::MAX_ACTIVE_HOLDS_PER_ACCOUNT`, 64) and one of its live contracts
/// (`mush_economy::MAX_LIVE_CONTRACTS_PER_PARTY`, 100), so one seller must not take them all. The
/// sales of one seller with every buyer together are bounded by
/// `mush_economy::MAX_OPEN_CONTRACTS_PER_ISSUER`. No sweep or record is sized by it.
pub const MAX_OPEN_SALES_PER_BUYER: usize = 12;

/// The refusal past [`MAX_OPEN_SALES_PER_BUYER`]. It ends by itself ([`sale_waits`]).
pub const SALES_STANDING: &str = "That buyer is still settling your last sales, so nothing was sold. Sell more in a minute or two.";

/// The refusal when the seller or the buyer has as many contracts open as are allowed, and some of them are
/// sales of this seller that are not settled. It ends by itself ([`sale_waits`]).
pub const SALES_SETTLING: &str =
    "Too many sales are still being settled, so nothing was sold. Sell more in a minute or two.";

/// **A governed core is not sold here** (doc 47 CO.13): its managed title moves only with it,
/// through the stored-core sale's own closed family.
pub const MANAGED_CORE_SALE: &str =
    "A governed core is sold with its title, at the fitting shop, not through a market offer.";

/// The **exact** words a quote that can no longer be honoured is refused with.
///
/// One string for every reason (D-E6-13, scenario 29): lapsed, a moved listing
/// revision, a bumped catalogue definition version, a moved declared artefact, a
/// halted maker, a retired vendor, and a listing that sold out first. A buyer who
/// watched the price and waited gets the same answer as one who never looked, and the
/// difference between "somebody else bought it" and "the shop re-priced" is not
/// readable off the refusal.
pub const STALE_QUOTE: &str = "That quote no longer stands — the terms moved or it lapsed. Ask for a new one; nothing was \
     charged.";

/// **An exact lot sells whole** (doc 48e, exchange G1; 48c #3, 48d C-01): a quote for any other
/// quantity is refused, `{n}` the lot's units. Its Consume moves the whole lot, so a part of one
/// could only fail at the prepare, after the buyer paid.
pub const WHOLE_LOT: &str = "That lot is sold whole: quote it at {n}.";

/// **Whether `quantity` is a quantity `listing` sells** (doc 48e, exchange G1): an exact lot's
/// whole quantity and nothing else; any other listing at most what it has.
#[must_use]
pub fn sells_quantity(listing: &crate::Listing, quantity: u64) -> bool {
    if listing.source.exact_lot().is_some() {
        quantity == listing.quantity
    } else {
        quantity <= listing.quantity
    }
}

/// Whether a quote is still good **right now** (D-E6-13, scenario 29).
///
/// Deterministic and total: it compares declared stamps for **equality** and never
/// re-prices. Every input is declared — the catalogue version, the listing's own
/// revision, and a hash of the declared catalogue code — so no hidden fact can move
/// it, which is E6b's D1 fix carried forward.
#[must_use]
pub fn is_current(ctx: &Ctx<'_>, q: &Quote) -> bool {
    // **The hold's own deadline** (doc 18 cut IC0). A `Supply::Lot` listing is backed
    // by a `mush-inventory` reservation with a deadline of its own, on the world's IC
    // clock, and nothing here read it: a quote taken against a lapsed hold passed every
    // declared-stamp check of `terms_stand`, the money leg came into force, and the matter leg
    // then refused inside the settling bundle — the buyer paid and held nothing. The
    // hold is read through the typed-state seam the composition delegated to this
    // crate (the sweep's own reconcile read), and **anything but a live hold refuses**:
    // lapsed, consumed, released, never placed, on another clock generation (K4a
    // refuses the comparison rather than expiring early, and so does the settle), or
    // unreadable from this context. Fail closed, because this is the point money moves.
    let held = |listing| {
        crate::lot::hold_standing(ctx, listing)
            .is_none_or(|standing| standing == crate::lot::HoldStanding::Live)
    };
    let store = ctx.w.module_state::<MarketStore>();
    terms_stand(ctx.w, q) && store.and_then(|s| s.listing(q.listing)).is_some_and(held)
}

/// **Whether the terms of a quote still stand**: [`is_current`] but for the hold behind a lot,
/// which only the market's own contexts read.
#[must_use]
pub fn terms_stand(w: &World, q: &Quote) -> bool {
    let now = w.now();
    if now >= q.expires.at {
        return false;
    }
    let Some(store) = w.module_state::<MarketStore>() else {
        return false;
    };
    let Some(listing) = store.listing(q.listing) else {
        return false;
    };
    if listing.revision != q.observed.listing || !sells_quantity(listing, q.quantity) {
        return false;
    }
    // **The listing's own deadline** (independent verify fold, M3). `quote` checks it
    // and `is_current` did not, so the vendor's declared window was enforced when the
    // price was asked for and dropped at the point money moves — and a quote TTL runs
    // to 30 days against a listing floor of 60 seconds, with nothing sweeping a lapsed
    // listing out of the store. The projection already treats such a listing as gone,
    // so the market was selling goods it publicly said were not for sale.
    if crate::projection::lapsed(listing.expires.at, listing.expires.clock, now) {
        return false;
    }
    let Some(entry) = store.entry_of(&q.catalog) else {
        return false;
    };
    if entry.definition_version != q.observed.definition_version
        || q.definition_version != entry.definition_version
    {
        return false;
    }
    if artefact_stamp(entry.representation, &q.catalog) != q.observed.artefact {
        return false;
    }
    // Doc 48 cut EX.2 (Q-48-52): the titled object is still in the state the quote priced.
    if asset_state(w, listing) != q.observed.state {
        return false;
    }
    // A retired vendor and a halted maker both stop honouring quotes; both are
    // declared facts about the seller, and neither is a probe. Doc 48 cut EX.1a: a
    // personal seller has no vendor row, and stops honouring them when it may no longer
    // trade (a person gone, an organization DL-06 has stopped).
    if listing.is_personal() {
        if !crate::seller::personal_trading(w, listing) {
            return false;
        }
    } else if store.vendor(listing.vendor).is_none_or(|v| !v.is_trading()) {
        return false;
    }
    if let Supply::Market { source } = listing.source {
        let Some(maker) = store.source(source) else {
            return false;
        };
        if maker.halted {
            return false;
        }
        // **A re-budget lapses the quotes it re-priced** (independent verify fold, M7).
        // `spread` is a live pricing input `price_for` reads at quote time; nothing
        // stamped it, so a staff correction of a mis-set spread left every outstanding
        // quote executing at the old price for the whole window. Re-pricing through the
        // listing invalidated a quote and re-pricing through the spread did not; now
        // both join the single `STALE_QUOTE` family.
        if q.observed.source != Some(maker.revision) {
            return false;
        }
    }
    true
}

/// The declared artefact stamp a quote binds to — a stable hash of the **declared**
/// catalogue code, and `None` when the entry conveys no titled artefact.
///
/// Deliberately **not** an `EconomicAsset.revision`: E6b's verify fold (D1) proved
/// that construct is an oracle, because every asset op bumps the revision and a
/// **covert** theft report is an asset op. A declared code is moved only by a
/// declared act.
#[must_use]
pub fn artefact_stamp(rep: Representation, catalog: &mush_economy::CatalogRef) -> Option<u64> {
    matches!(rep, Representation::Asset).then(|| declared_hash(catalog.code.as_str()))
}

/// Which declared clock a quote's expiry is on (answer 11, D-E6-13).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum QuoteWindow {
    /// An in-person session: `QUOTE_TTL_LIVE`, on `RealUtc`.
    Live,
    /// An asynchronous offer: `QUOTE_TTL_REMOTE`, on `RealUtc`.
    Remote,
}

/// Everything `+market/quote` was asked for.
#[derive(Clone, Debug)]
pub struct QuoteRequest {
    /// Which listing.
    pub listing: ListingId,
    /// How many units.
    pub quantity: u64,
    /// Which declared window.
    pub window: QuoteWindow,
    /// The seconds each window lasts, from configuration.
    pub ttl_live: i64,
    /// The seconds a remote window lasts, from configuration.
    pub ttl_remote: i64,
    /// How the asker is present (doc 18 §4.3, cut IC7): a typed verb is
    /// [`Presence::Here`](crate::Presence::Here).
    pub presence: crate::module::Presence,
}

/// **Whether `buyer` may be quoted `listing` at all**, whatever the quantity: [`quote`] asks this
/// first, and a feed that shows an ask before the purchase asks it too. Whether the listing still
/// has the goods and its hold is what a quote finds.
///
/// # Errors
///
/// [`MarketError`], as [`quote`]'s.
pub fn may_quote(
    w: &World,
    buyer: ObjId,
    listing: ListingId,
    presence: crate::module::Presence,
) -> Result<(), MarketError> {
    quotable(w, buyer, listing, presence).map(drop)
}

/// The listing, when `actor` may be quoted it.
fn quotable(
    w: &World,
    actor: ObjId,
    listing: ListingId,
    presence: crate::module::Presence,
) -> Result<Listing, MarketError> {
    let buyer = PrincipalId::Object(actor);
    let store = w.module_state::<MarketStore>();
    let Some(listing) = store.and_then(|s| s.listing(listing).cloned()) else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    // The existence-hiding gate comes first, and it is the same answer a nonexistent
    // listing gets.
    if !may_view_listing(w, actor, &listing) {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    }
    // Doc 18 cut IC8 (lead ruling L14): a standing bid buys and sells nothing, so it is
    // never quoted — refused before any write (the lapsed-quote sweep of `quote` writes).
    if listing.source.is_wanted() {
        return Err(MarketError::bad(WANTED_IS_A_BID));
    }
    // Doc 48 cut EX.1a (Q-48-5, doc 48a A-14): a private offer is quoted to its one buyer
    // and nobody else. Its seller and staff may see it; neither may take it up.
    if listing.private_to.as_ref().is_some_and(|to| *to != buyer) {
        return Err(MarketError::bad(crate::seller::PRIVATE_TO_OTHER));
    }
    if listing.is_personal() {
        // A personal seller has no vendor row (Q-48-44). Their own listing is theirs to
        // withdraw, not to buy; and a seller gone stops honouring it, as a retired vendor
        // does.
        if mush_economy::acts_for(w, actor, &listing.seller) {
            return Err(MarketError::bad(
                crate::seller::OWN_LISTING.replace("{listing}", &listing.id.0.to_string()),
            ));
        }
        if !crate::seller::personal_trading(w, &listing) {
            return Err(MarketError::bad(STALE_QUOTE));
        }
    } else {
        let Some(vendor) = store.and_then(|s| s.vendor(listing.vendor)) else {
            return Err(MarketError::NoStanding(NO_SUCH_LISTING));
        };
        // A retired vendor and an organization DL-06 has stopped both refuse the same
        // way — one `STALE_QUOTE`, one family (independent verify fold, M4).
        if !vendor.is_trading() || !crate::api::org_may_trade(w, vendor.org) {
            return Err(MarketError::bad(STALE_QUOTE));
        }
    }
    // **The presence gate** (doc 18 §4.3, cut IC7): a governed venue says in its own
    // words why the asker cannot trade there, and no quote is written. No gate is the
    // pre-IC7 behaviour exactly.
    if let Some(gate) = crate::module::venue_gate(w) {
        gate.admit(w, actor, &listing.market, None, presence)
            .map_err(|r| MarketError::bad(r.line))?;
    }
    // Doc 50 unit LW.1 (Q-50-65): the public board asks the law of the buyer too.
    if let Ok(commodity) = mush_core::CanonicalId::new(listing.catalog.code.as_str()) {
        crate::module::law_of_trade(
            w,
            &buyer,
            &listing.market,
            &commodity,
            listing.private_to.is_some(),
        )?;
    }
    Ok(listing)
}

/// **Issue a quote** (B6, B7, B8).
///
/// A maker's budgets are checked **here**, before the quote is issued — never at
/// accept (D-E6-15): a maker that has run out simply stops quoting, and there is no
/// half-committed state to unwind. An availability test, when the entry declares one,
/// is resolved by the wiring-frozen provider table and **recorded on the quote**,
/// binding thereafter; a failure refuses **without charging**, because nothing has
/// been charged.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn quote(ctx: &mut Ctx<'_>, req: &QuoteRequest) -> Result<QuoteId, MarketError> {
    let buyer = PrincipalId::Object(ctx.actor);
    let listing = quotable(ctx.w, ctx.actor, req.listing, req.presence)?;
    let Some(entry) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&listing.catalog).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    let quantity = req.quantity.max(1);
    // Doc 48e (exchange G1): an exact lot is quoted whole or not at all.
    if listing.source.exact_lot().is_some() && quantity != listing.quantity {
        return Err(MarketError::bad(
            WHOLE_LOT.replace("{n}", &listing.quantity.to_string()),
        ));
    }
    if quantity > listing.quantity {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    if ctx.w.now() >= listing.expires.at {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    // **The hold behind a lot listing** (doc 18 cut IC0): a hold that has lapsed or
    // gone refuses the quote in the same words a lapsed listing does. A hold this
    // context cannot read (no lot supply composed, or a detached typed-state reader)
    // is not a refusal here — a quote reserves nothing, and `is_current` makes the
    // same read, fail-closed, at the point money moves.
    if crate::lot::hold_standing(ctx, &listing).is_some_and(|standing| {
        matches!(
            standing,
            crate::lot::HoldStanding::Lapsed | crate::lot::HoldStanding::Gone
        )
    }) {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    // Doc 48 cut EX.2 (Q-48-52): the titled object's state, pinned on the quote. A person's
    // object is listed only through the seam, so a personal listing whose object the seam no
    // longer answers for cannot be priced at all.
    let observed_state = asset_state(ctx.w, &listing);
    if listing.is_personal() && listing.object.is_some() && observed_state.is_none() {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    if !asset_admitted(ctx, &listing) {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    let Some(unit) = checked_price_for(&listing, ctx.w.module_state::<MarketStore>()) else {
        return Err(MarketError::bad(STALE_QUOTE));
    };
    let Some(total) = checked_total_for(unit, quantity) else {
        return Err(MarketError::bad(
            "That quantity and price exceed the market's limit.",
        ));
    };
    // ---- B8: every budget, before the quote is issued ---------------------
    let mut observed_source: Option<u64> = None;
    if let Supply::Market { source } = listing.source {
        let Some(maker) = ctx
            .w
            .module_state::<MarketStore>()
            .and_then(|s| s.source(source).cloned())
        else {
            return Err(MarketError::NoStanding(NO_SUCH_LISTING));
        };
        let now = ctx.w.now();
        let maker = maker.rolled(now);
        observed_source = Some(maker.revision);
        let Some(loss) = checked_booked_loss(&entry, unit, quantity) else {
            return Err(MarketError::bad(maker_refusal("loss")));
        };
        if let Some(why) = maker.refuses(total, loss) {
            return Err(MarketError::bad(maker_refusal(why)));
        }
        // A maker that cannot pay for its own side is out of cash, and cash is the
        // fourth budget. It is asked the same way the vendor's is: of the account.
        if !can_cover_inventory(ctx, &maker) {
            return Err(MarketError::bad(maker_refusal("cash")));
        }
    }
    // ---- the per-buyer cap, sweeping the lapsed ones it passes ------------
    let mine: Vec<QuoteId> = ctx
        .w
        .module_state::<MarketStore>()
        .map(|s| {
            s.quotes_of_buyer(&buyer)
                .filter(|q| !q.is_trade())
                .map(|q| q.id)
                .collect()
        })
        .unwrap_or_default();
    let mut open = 0usize;
    let mut sweep: Vec<QuoteId> = Vec::new();
    for id in mine {
        let Some(q) = ctx
            .w
            .module_state::<MarketStore>()
            .and_then(|s| s.quote(id).cloned())
        else {
            continue;
        };
        if q.contract.is_some() || is_current(ctx, &q) {
            open = open.saturating_add(1);
        } else if sweep.len() < MAX_LAPSED_SWEEP_PER_CALL {
            sweep.push(id);
        }
    }
    for id in sweep {
        del_quote(ctx, id);
    }
    if open >= MAX_OPEN_QUOTES_PER_BUYER {
        return Err(MarketError::bad(
            "You hold as many open quotes as the market allows; take one up or let one lapse.",
        ));
    }
    // **Only OPEN offers count against the ceiling** (independent verify fold, R4). The
    // check counted trade-tape rows too, and the tape had no ceiling of its own: 64
    // traded pairs at `MAX_TRADES_PER_PAIR` filled `MAX_QUOTES`, and every buyer read
    // "The market is busy; try later." for ever with no new trade possible to evict
    // anything. The tape now has `MAX_TRADE_ROWS` and evicts oldest-settlement-first
    // across pairs, so a busy history can never refuse a fresh quote.
    if ctx
        .w
        .module_state::<MarketStore>()
        .is_some_and(|s| s.open_quotes() >= MAX_QUOTES.saturating_sub(MAX_TRADE_ROWS))
    {
        return Err(MarketError::bad("The market is busy; try later."));
    }
    // ---- B7: the recorded availability test -------------------------------
    let availability = match &entry.availability {
        AvailabilityRule::None | AvailabilityRule::Attested => None,
        rule @ AvailabilityRule::Test { .. } => {
            let outcome = crate::module::resolve_availability(ctx, rule, &entry.catalog);
            match outcome {
                None => {
                    return Err(MarketError::bad(
                        "Nothing on this server can say whether that can be got hold of.",
                    ));
                }
                Some(o) if !o.passed => {
                    // A failure refuses **without charging** — there is nothing to
                    // charge, because a quote is asked for before any money moves.
                    return Err(MarketError::bad(format!(
                        "Nobody can lay hands on one right now ({}). Nothing was charged.",
                        o.note
                    )));
                }
                Some(o) => Some(o),
            }
        }
    };
    let ttl = match req.window {
        QuoteWindow::Live => req.ttl_live.clamp(60, 7 * 86_400),
        QuoteWindow::Remote => req.ttl_remote.clamp(60, 30 * 86_400),
    };
    let now = ctx.w.now();
    let Some(id) = ctx
        .w
        .module_state_mut::<MarketStore>()
        .and_then(MarketStore::alloc_quote)
    else {
        return Err(MarketError::bad("The quote-id allocator is exhausted."));
    };
    put_quote(
        ctx,
        Quote {
            id,
            listing: listing.id,
            buyer,
            seller: listing.seller.clone(),
            catalog: listing.catalog.clone(),
            market: listing.market.clone(),
            visibility: listing.visibility,
            source: match listing.source {
                Supply::Market { source } => Some(source),
                Supply::Stock { .. }
                | Supply::Procurement { .. }
                | Supply::Lot { .. }
                | Supply::Wanted { .. } => None,
            },
            price: unit,
            quantity,
            // Nothing is booked until the deal is in force; `accept` stamps what it
            // actually spent, and the return leg subtracts exactly that (M5).
            booked_loss: Amount::ZERO,
            activated: false,
            self_dealt: false,
            definition_version: entry.definition_version,
            observed: ObservedRevisions {
                definition_version: entry.definition_version,
                listing: listing.revision,
                artefact: artefact_stamp(entry.representation, &listing.catalog),
                source: observed_source,
                state: observed_state,
            },
            expires: EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: now.saturating_add(ttl),
            },
            availability,
            contract: None,
            settled: None,
            lot: None,
            drawn_at: None,
            cuts: Vec::new(),
            basis: Amount::ZERO,
            revision: 1,
        },
    );
    persist_meta(ctx);
    Ok(id)
}

/// The one refusal every exhausted budget gets — the **same** [`STALE_QUOTE`] string
/// `+market/accept` answers with (independent verify fold, D2).
///
/// It used to name the budget, which made `+market/quote` a free, unlimited solvency
/// oracle on a market maker's organization wallet: a refused quote writes no record and
/// consumes no per-buyer slot, so a stranger could poll `run out of cash` and watch an
/// org wallet cross zero — while `@account/show` on that very account answers them
/// `No such account.` under the economy's existence-hiding rule. It also split
/// D-E6-13: the same fact was `STALE_QUOTE` from one verb and a named reason from the
/// other. Staff keep the detail, on the tracing line, where a buyer is not.
fn maker_refusal(which: &str) -> String {
    tracing::debug!(budget = which, "market: a maker refused a quote");
    STALE_QUOTE.to_string()
}

/// Checked total cost (`unit * quantity`), returning `None` on non-positive
/// unit price, zero quantity, or `i64` overflow.
pub(crate) fn checked_total_for(unit: Amount, quantity: u64) -> Option<Amount> {
    if unit.minor() <= 0 || quantity == 0 {
        return None;
    }
    let qty = i64::try_from(quantity).ok()?;
    unit.minor().checked_mul(qty).map(Amount::from_minor)
}

/// What a sale of `quantity` at `unit` books against a maker's **loss** budget,
/// using checked arithmetic so large quantities never silently saturate below
/// the real loss.
///
/// A maker selling *above* the catalogue's reference price books no loss; a maker
/// selling below books the difference, and its loss budget is what stops it selling the
/// world cheaply. The one place the arithmetic lives, so the spend leg and the quote's
/// own check cannot compute it two ways (independent verify fold, M5).
fn checked_booked_loss(
    entry: &crate::record::CatalogEntry,
    unit: Amount,
    quantity: u64,
) -> Option<Amount> {
    let baseline = entry.baseline.unwrap_or(Amount::ZERO).minor();
    let diff = baseline.checked_sub(unit.minor())?;
    if diff <= 0 {
        return Some(Amount::ZERO);
    }
    let qty = i64::try_from(quantity).ok()?;
    diff.checked_mul(qty).map(Amount::from_minor)
}

/// Whether the maker's own cash account can still back a purchase at all.
fn can_cover_inventory(ctx: &Ctx<'_>, maker: &crate::record::MarketSource) -> bool {
    ctx.w
        .module_state::<EconomyStore>()
        .and_then(|s| {
            s.snapshot().account(maker.cash).map(|a| {
                a.posted_balance
                    .minor()
                    .saturating_sub(a.held_amount.minor())
                    > 0
            })
        })
        .unwrap_or(false)
}

/// Checked listing unit price, scaling in `i128` before dividing by `1_000` so
/// large prices never silently collapse via `i64` saturation. Returns `None`
/// when `l.price <= 0` or the spread-adjusted price overflows `i64`.
pub(crate) fn checked_price_for(l: &Listing, store: Option<&MarketStore>) -> Option<Amount> {
    if l.price.minor() <= 0 {
        return None;
    }
    let Supply::Market { source } = l.source else {
        return Some(l.price);
    };
    let Some(spread) = store.and_then(|s| s.source(source)).map(|s| s.spread) else {
        return Some(l.price);
    };
    let factor = 1_000_i128.checked_add(i128::from(spread))?;
    let scaled = i128::from(l.price.minor()).checked_mul(factor)? / 1_000;
    let minor = i64::try_from(scaled).ok()?;
    Some(Amount::from_minor(minor.max(1)))
}

/// A listing's unit price — **the one price every surface reads** (independent verify
/// fold, D4).
///
/// Stock and procurement ask their own price; a maker's is the listing price moved by
/// its declared spread, which is a **trading policy** and never a substitute for
/// funding (doc 10 7A). The adjusted price is deliberately never written onto the
/// `Listing` (it would drift on a re-budget), so `projection` and `commands` call this
/// instead: before they did, `+market/list` and the published band advertised a
/// pre-spread price nobody paid, while `last_trade` published the post-spread one the
/// deal actually executed at — the safe projection publishing a band that need not
/// contain its own last trade.
pub(crate) fn price_for(l: &Listing, store: Option<&MarketStore>) -> Amount {
    if let Some(exact) = checked_price_for(l, store) {
        return exact;
    }
    let Supply::Market { source } = l.source else {
        return l.price;
    };
    let Some(spread) = store.and_then(|s| s.source(source)).map(|s| s.spread) else {
        return l.price;
    };
    let factor = 1_000_i128 + i128::from(spread);
    let scaled = (i128::from(l.price.minor()) * factor) / 1_000;
    let clamped = scaled.clamp(1, i128::from(i64::MAX));
    Amount::from_minor(i64::try_from(clamped).unwrap_or(i64::MAX))
}

/// **Take a quote up**: draft, offer, place the buyer's escrow, and let the vendor
/// accept programmatically (B6).
///
/// Returns the contract. Every refusal before `offer_contract` leaves the world
/// untouched, and a refused vendor accept cancels the draft, so a buyer never ends up
/// with a standing escrow against a deal the vendor could not take.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn accept(ctx: &mut Ctx<'_>, id: QuoteId) -> Result<ContractId, MarketError> {
    accept_into(ctx, id, None)
}

/// **Take a quote up, naming where a lot-represented purchase is delivered** (E7r2 P1).
///
/// `destination` is `None` for every E6c representation and for a buyer who named
/// none; a `Supply::Lot` purchase needs one, because matter has to arrive somewhere and
/// `mush-inventory`'s endpoints are E3 vaults rather than a person. It must be an
/// endpoint the BUYER may take from — `+market/accept <quote>=<vault>` — and naming one
/// they may not is refused identically to naming one that does not exist.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn accept_into(
    ctx: &mut Ctx<'_>,
    id: QuoteId,
    destination: Option<mush_inventory::EndpointRef>,
) -> Result<ContractId, MarketError> {
    accept_at(ctx, id, destination, crate::module::Presence::Here)
}

/// **Take a quote up under a declared presence** (doc 18 §4.3, cut IC7) — the one accept
/// path; [`accept_into`] is this with [`Presence::Here`](crate::Presence::Here), and
/// IC11's executor calls it with `Presence::Ship(hull)`.
///
/// Every refusal returns before `offer_contract`, so nothing is escrowed or charged:
/// the presence gate (its own words), the governed-endpoint rule
/// ([`PORT_ONLY_ENDPOINT`]), the capacity pre-check (the provider's words, or
/// [`CAPACITY_UNREADABLE`]), and for a Draw the storefront's available stock and the
/// composed `market` fact namespace.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn accept_at(
    ctx: &mut Ctx<'_>,
    id: QuoteId,
    destination: Option<mush_inventory::EndpointRef>,
    presence: crate::module::Presence,
) -> Result<ContractId, MarketError> {
    let Some(mut q) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote(id).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    };
    if q.buyer != PrincipalId::Object(ctx.actor) {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    }
    if q.contract.is_some() || q.is_trade() {
        return Err(MarketError::bad("That quote has already been taken up."));
    }
    // Doc 18 cut IC8 (lead ruling L14): a quote naming a standing bid is refused before
    // any write, in the bid's own words (`quote` never writes one; this is the belt).
    if ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(q.listing))
        .is_some_and(|l| l.source.is_wanted())
    {
        return Err(MarketError::bad(WANTED_IS_A_BID));
    }
    // Doc 48 cut EX.1a (Q-48-5, doc 48a A-14): the accept refuses anyone but a private
    // offer's one buyer, in its own words and before anything else about the quote,
    // whatever quote they hold.
    if ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(q.listing))
        .and_then(|l| l.private_to.as_ref())
        .is_some_and(|to| *to != q.buyer)
    {
        return Err(MarketError::bad(crate::seller::PRIVATE_TO_OTHER));
    }
    // One refusal for every stale reason (D-E6-13): lapsed, re-priced, re-versioned,
    // sold out, halted, retired. Deterministic, and it re-prices nothing.
    if !is_current(ctx, &q) {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    let Some(listing) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(q.listing).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    };
    // Doc 48 cut EX.2: the seam still admits a person's titled object, as the same entry.
    if !asset_admitted(ctx, &listing) {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    // Doc 48 cut EX.1a (Q-48-44): a personal seller has no vendor row; its listing names
    // its own account.
    let vendor = if listing.is_personal() {
        None
    } else {
        let Some(vendor) = ctx
            .w
            .module_state::<MarketStore>()
            .and_then(|s| s.vendor(listing.vendor).cloned())
        else {
            return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
        };
        Some(vendor)
    };
    let Some(payee) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| crate::seller::seller_account(s, &listing))
    else {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    };
    let Some(entry) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&q.catalog).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    };
    let representation = entry.representation;
    // **DL-06 reaches the market** (independent verify fold, M4): a `Dissolving`
    // organization may settle what it already agreed to and may not agree to more; a
    // `Suspended` or `Closed` one may do neither. Fail closed, exactly as
    // `Vendor::is_trading` does.
    let trading = match &vendor {
        Some(vendor) => crate::api::org_may_trade(ctx.w, vendor.org),
        None => crate::seller::personal_trading(ctx.w, &listing),
    };
    if !trading {
        return Err(MarketError::bad(STALE_QUOTE));
    }
    // ---- doc 18 cut IC7: what matter this sells, and the presence gate ----
    //
    // `lot_matter` is the one accessor (a hold-backed `Supply::Lot`, a drawn
    // `Supply::Stock` on a lot entry, or neither). A non-lot purchase meets the gate
    // here with no endpoint; a lot purchase meets it below, once its destination is
    // known. No gate is the pre-IC7 behaviour exactly.
    let matter = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.lot_matter(&listing));
    let gate = crate::module::venue_gate(ctx.w);
    if matter.is_none()
        && let Some(gate) = &gate
    {
        gate.admit(ctx.w, ctx.actor, &listing.market, None, presence)
            .map_err(|r| MarketError::bad(r.line))?;
    }
    // **A maker's budgets bound selling, not merely quoting** (independent verify fold,
    // M2). A quote reserves nothing (OPEN 4), so N quotes taken out against N listings
    // behind one maker each saw `volume_used`/`loss_used` at their pre-sale value, all
    // passed, and all charged: both budgets were exceeded without limit, because
    // `is_current` consults only `halted`. The value is the very one `charge_budgets`
    // computes a few lines below, so the check costs nothing and cannot disagree.
    let Some(total) = q.checked_total() else {
        return Err(MarketError::bad(STALE_QUOTE));
    };
    let Some(booked) = checked_booked_loss(&entry, q.price, q.quantity) else {
        return Err(MarketError::bad(STALE_QUOTE));
    };
    if let Supply::Market { source } = listing.source {
        let now = ctx.w.now();
        let refused = ctx
            .w
            .module_state::<MarketStore>()
            .and_then(|s| s.source(source).cloned())
            .map_or(Some("gone"), |m| m.rolled(now).refuses(total, booked));
        if let Some(why) = refused {
            tracing::debug!(
                budget = why,
                quote = q.id.0,
                "market: a maker refused a sale"
            );
            return Err(MarketError::bad(STALE_QUOTE));
        }
    }
    let Some(instrument) = crate::api::account_instrument(ctx, payee) else {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    };
    // **The goods leg, before any money moves** (independent verify fold, M1). The
    // market cannot know what a commodity entry settles in — that is the provider's
    // rule — so it asks the frozen table the question it will be asked at settlement,
    // and a provider that already knows it cannot deliver refuses the purchase here
    // rather than at settlement, where the money has gone. A provider that will not
    // answer (`None`) leaves the accept exactly as it was: this is a pre-check, never a
    // second authority.
    // ---- E7r2: P1 — the lot leg's own pre-check, before any money moves ----
    //
    // The same shape as `cannot_deliver` above and for the same reason: a purchase the
    // matter leg cannot honour must be refused with the buyer's money still theirs.
    // The destination is checked against `may_take_from_vault` — cut 2's exported
    // `may_take` — so naming a stranger's vault reads exactly like naming a vault that
    // does not exist, and the seller's own endpoint is refused because
    // `settle_sale` writes one `lot_census` key per endpoint (and a Draw from an
    // endpoint into itself moves nothing).
    let destination = match &matter {
        Some(m) => Some(lot_precheck(
            ctx,
            &q,
            &listing,
            m,
            destination,
            gate.as_ref(),
            presence,
        )?),
        None => None,
    };
    // P2-MOD-30 (Doc 50 unit LW.1): re-check the venue's trade law at acceptance, so a buyer who
    // became restricted or lost papers after taking a quote (up to 30d remote TTL) cannot still
    // execute a public purchase of a restricted good.
    if let Ok(commodity) = mush_core::CanonicalId::new(listing.catalog.code.as_str()) {
        crate::module::law_of_trade(
            ctx.w,
            &q.buyer,
            &listing.market,
            &commodity,
            listing.private_to.is_some(),
        )?;
    }
    // Doc 18 cut IC7: a Draw's cutoff, computed before any money moves so an
    // unrepresentable instant refuses rather than taking the money for a deal whose
    // window cannot be written (checked arithmetic, real seconds).
    let accepted_at = ctx.w.now();
    // Doc 48e (exchange G2; 48c #1, 48d C-02): a hold-backed sale settles only on proof the lot
    // moved, as a Draw does: the same window, cutoff and `market.lot.drawn` fact, answered from
    // the receipt its Consume writes. Before, its one condition was the window, so a Consume
    // dropped or refused at prepare still paid the seller for nothing.
    let draw_by = match &matter {
        Some(LotMatter::Draw { .. } | LotMatter::Hold { .. }) => Some(
            accepted_at
                .checked_add(DRAW_WINDOW_SECS)
                .and_then(|t| t.checked_sub(DRAW_SETTLE_MARGIN_SECS))
                .ok_or_else(|| MarketError::bad(UNDELIVERABLE))?,
        ),
        None => None,
    };
    // Doc 48e (exchange G2): the leg is staged after the money is in force, so a queued
    // submission this step, or a full engine queue, refuses before any contract (the sale into
    // a bid's rule).
    if matter.is_some() {
        if ctx.authoritative_pending(ctx.actor) {
            return Err(MarketError::bad(SELL_BUSY));
        }
        if ctx.authoritative_queue_full() {
            return Err(MarketError::bad(SELL_QUEUE_FULL));
        }
    }
    // Doc 48 cut EX.2: a sale pinned to its object's state settles on the market's own
    // fact, so somebody must answer it (the Draw's precheck).
    if q.observed.state.is_some() && !mush_economy::has_fact_provider(ctx.w, crate::store::NS) {
        return Err(MarketError::bad(UNDELIVERABLE));
    }
    // A listing with a lot leg (frozen at publication, IC14 L8) is delivered by that leg,
    // whatever its entry now says.
    if matter.is_none()
        && let Some(why) = crate::module::cannot_deliver(ctx, &q, representation)
    {
        tracing::info!(
            quote = q.id.0,
            why,
            "market: a purchase was refused undeliverable"
        );
        return Err(MarketError::bad(UNDELIVERABLE));
    }
    let Some(buyer_account) = principal_account(ctx, &instrument, &q.buyer) else {
        return Err(MarketError::bad(
            "You have no account this market can be paid from.",
        ));
    };
    // Doc 48 cut EX.4 (Q-48-8, -56): a person's sale pays the venue's cut and levy and any
    // proceeds policy's share beside the seller; a vendor's pays the vendor the whole price.
    // Doc 48e (exchange G5): a person's lot ask's policy share, frozen on the quote with its
    // lot leg below, so the policy is told of the sale when it settles (`settled_sale`).
    let mut frozen = None;
    let payouts = if listing.is_personal() {
        frozen = crate::fees::ask_policy_proceeds(ctx.w, &listing, &q.buyer, q.quantity, q.price)?
            .filter(|p| !p.cuts.is_empty() || p.basis.minor() > 0);
        crate::fees::personal_ask_payouts(ctx.w, &listing, &q.buyer, q.quantity, q.price, payee)?
    } else {
        vec![PayoutShare {
            to: payee,
            share: Share::Exact(total),
        }]
    };
    let spec = purchase_spec(
        &q,
        &listing,
        total,
        payouts,
        representation,
        buyer_account,
        accepted_at,
        draw_by.map(|_| (q.id, accepted_at)),
    );
    // The seller is told of a contract as soon as it is offered, so a buyer who cannot pay is
    // refused before that.
    key_decided(ctx)?;
    match mush_economy::may_place_escrow(ctx.w, &q.buyer, buyer_account, total, None) {
        Ok(true) => {}
        Ok(false) => return Err(MarketError::bad(BUY_NEEDS_APPROVAL)),
        Err(e) => {
            return Err(MarketError::bad(own_accept_refusal(
                &e,
                q.id,
                BUY_NOT_AGREED,
            )));
        }
    }
    let contract = mush_economy::offer_contract(ctx, spec).map_err(MarketError::Contract)?;
    // **The link is written before either acceptance** (independent verify fold, R9a).
    // It used to be written after `accept_contract_as` returned, so `by_quote_contract`
    // was empty for the whole of activation: the day any path settles inline at
    // activation — a `deterministic` contract whose only condition is an
    // already-satisfied `Before` is the candidate — `quote_of_contract` would answer
    // `None`, the observer would return early, and the trade row and the delivery would
    // be lost silently. On every failure path below `cancel_contract` emits a
    // `Cancelled` whose arm deletes the row, so writing early costs nothing.
    q.contract = Some(contract);
    q.booked_loss = booked;
    // **The public tape is not the seller's own to print** (independent verify fold,
    // M12), recorded here because affiliation is a fact about the world at the moment
    // the deal was struck, not about whoever folds the projection later.
    q.self_dealt = mush_economy::acts_for(ctx.w, ctx.actor, &q.seller);
    q.revision = q.revision.saturating_add(1);
    put_quote(ctx, q.clone());
    // The **buyer is the issuer** (E4b2's rule) and accepts first: that is what
    // places their consideration hold, under their own account's debit authority.
    match mush_economy::accept_contract(ctx, contract) {
        Ok(AcceptOutcome::Accepted { .. }) => {}
        Ok(AcceptOutcome::NeedsApproval(_)) => {
            let _ = mush_economy::cancel_contract(ctx, contract);
            return Err(MarketError::bad(BUY_NEEDS_APPROVAL));
        }
        Err(e) => {
            let _ = mush_economy::cancel_contract(ctx, contract);
            return Err(MarketError::bad(own_accept_refusal(
                &e,
                q.id,
                BUY_NOT_AGREED,
            )));
        }
    }
    // The **vendor organization accepts programmatically** through E6b's
    // `with_party_caps` (G8) — or, since doc 18 cut IC7, through the composition's
    // content-resolved party-cap source, asked only after the table said no. Neither
    // grants any money authority whatever: the accept still runs `accept_core`, still
    // places the vendor's escrow (there is none here — it owes no consideration) under
    // the org account's own authority, and still refuses when the org cannot stand
    // behind the deal.
    //
    // Doc 48 cut EX.1a (Q-48-50): a personal seller accepts by **standing**: the listing
    // is their acceptance within its own terms, which the composition-frozen
    // `ListingAcceptance` checks against this very contract, so the sale settles while
    // they are away. They owe nothing, so nothing of theirs is escrowed.
    match &vendor {
        Some(vendor) => {
            let vendor_principal = PrincipalId::Organization(vendor.org);
            match mush_economy::accept_contract_as(ctx, contract, &vendor_principal) {
                Ok(AcceptOutcome::Accepted { .. }) => {}
                Ok(AcceptOutcome::NeedsApproval(_)) | Err(_) => {
                    let _ = mush_economy::cancel_contract(ctx, contract);
                    return Err(MarketError::bad(
                        "That vendor cannot complete the sale right now. Nothing was agreed.",
                    ));
                }
            }
        }
        None => {
            match mush_economy::accept_contract_standing(ctx, contract, &listing.seller, None) {
                Ok(mush_economy::StandingAccepted {
                    outcome: AcceptOutcome::Accepted { .. },
                    ..
                }) => {}
                Ok(_) | Err(_) => {
                    let _ = mush_economy::cancel_contract(ctx, contract);
                    return Err(MarketError::bad(crate::seller::SELLER_GONE));
                }
            }
        }
    }
    // ---- E7r2: P1 — the matter leg, at the SAME serialization point ----
    //
    // OPEN 1's default: the consume is ONE `Ctx::submit_authoritative` from
    // `+market/accept`, staged at the activation E6c already serializes on. Keeping
    // `+market` on the compatibility lane and deferring the consume to a sweep arm
    // would open a paid-but-unconsumed window the reservation was placed to close, and
    // a GOD tick may not stage an authoritative submission at all (the tick-cadence
    // rule). The money is escrowed and the contract is in force by the time this runs,
    // so **a lot is never consumed without the money leg**: every refusal above
    // returns before it, and a settle that never activates consumes nothing.
    //
    // Doc 18 cut IC7: the terms the money was taken for are frozen on the quote first
    // (`Quote::lot`, written by the final `put_quote` below), and the leg is built from
    // them — `consume` for a hold-backed sale, `draw` for a drawn one — carrying the
    // contract, so a re-stage (`restage_draw`) is byte-identical and the paid-leg
    // projection offers it only to this buyer.
    if let (Some(matter), Some(destination)) = (&matter, destination) {
        let paid = PaidLot {
            kind: matter.kind(),
            source: LotEndpoint(matter.source()),
            destination: LotEndpoint(destination),
            commodity: LotCommodity(matter.commodity().clone()),
            grade: match matter {
                LotMatter::Hold { grade, .. } => *grade,
                LotMatter::Draw { .. } => 0,
            },
            accepted_at,
            draw_by,
            marker: None,
            lot: match matter {
                LotMatter::Hold { lot, .. } => *lot,
                LotMatter::Draw { .. } => None,
            },
        };
        if !crate::lot::stage(ctx, &paid_leg(&q, &paid, contract)) {
            // The money is in force and no leg was staged: a composition defect. The sale
            // then never sees its fact and expires with a refund at its window (doc 48e, G2:
            // a hold-backed one too, no longer §9 risk 3).
            tracing::error!(
                quote = q.id.0,
                contract = contract.0,
                "market: a paid lot leg could not be staged"
            );
        }
        q.lot = Some(paid);
        if let Some(p) = frozen {
            q.cuts = p.cuts;
            q.basis = p.basis;
        }
    }
    // **The single serialization point** (OPEN 4): the listing's quantity decrements
    // when — and only when — the contract came into force. A quote reserved nothing,
    // so two quotes on the last unit are a race the economy already serialized, and
    // the loser reads `STALE_QUOTE` above with nothing charged.
    commit_quantity(ctx, &listing, q.quantity);
    // …and the maker's budgets are **consumed** at the same point, for the same
    // reason: a budget that is checked and never spent is not a budget, and a maker
    // would quote for ever however much it had already sold. It is the activation
    // rather than the settlement because that is the moment the deal is in force,
    // and because a cancelled or expired deal gives it back below.
    charge_budgets(ctx, &q, 1);
    // The deal is in force, and only now may a cancellation give anything back (R9).
    let needs_fast_settle = matter.is_none() && q.observed.state.is_none();
    q.activated = true;
    q.revision = q.revision.saturating_add(1);
    put_quote(ctx, q);
    if let Some(store) = ctx.w.module_state_mut::<MarketStore>() {
        store.note_trade_started(contract);
    }
    if needs_fast_settle {
        mush_economy::request_fast_settle(ctx, contract);
    }
    Ok(contract)
}

/// The paid lot leg one activated quote's frozen terms stage (doc 18 cut IC7): the same
/// leg at accept and at every re-stage, so its parameters and key are byte-identical.
///
/// Doc 18 cut IC10: a sale into a bid's leg (`Deliver`) acts on the **source** — the
/// seller's own endpoint — and names the house's storefront as its destination; the
/// buyer's legs act on the destination and name none.
fn paid_leg(q: &Quote, lot: &PaidLot, contract: ContractId) -> crate::lot::LotLeg {
    let (op, endpoint, destination) = match lot.kind {
        PaidKind::Hold => (crate::lot::LotOp::Consume, lot.destination.0, None),
        PaidKind::Draw => (crate::lot::LotOp::Draw, lot.destination.0, None),
        PaidKind::Deliver => (
            crate::lot::LotOp::Deliver,
            lot.source.0,
            Some(lot.destination.0),
        ),
    };
    crate::lot::LotLeg {
        op,
        listing: q.listing,
        endpoint,
        source: lot.source.0,
        destination,
        commodity: lot.commodity.0.clone(),
        quantity: q.quantity,
        grade: lot.grade,
        contract: Some(contract),
        lot: lot.lot,
    }
}

/// **A lot purchase's pre-checks, before any money moves** (E7r2 P1, extended by doc 18
/// §4.3 in cut IC7). Returns the destination endpoint.
///
/// In order: the destination (the named one, else the gate's `endpoint_for`, else the
/// E7r2 refusal); custody of it and not the source; the gate's `admit` with the
/// endpoint; the governed-endpoint rule (lead 2e: only a Draw from one of the venue's
/// own port institutions delivers into a governed endpoint); the capacity pre-check;
/// and for a Draw the storefront's available stock and the composed `market` fact
/// namespace (a Draw sale whose fact nobody answers would never settle).
#[allow(clippy::too_many_arguments)]
fn lot_precheck(
    ctx: &Ctx<'_>,
    q: &Quote,
    listing: &Listing,
    matter: &LotMatter,
    destination: Option<mush_inventory::EndpointRef>,
    gate: Option<&std::sync::Arc<dyn crate::module::VenueGate>>,
    presence: crate::module::Presence,
) -> Result<mush_inventory::EndpointRef, MarketError> {
    let destination = destination
        .or_else(|| gate.and_then(|g| g.endpoint_for(ctx.w, ctx.actor, &listing.market, presence)));
    let Some(destination) = destination else {
        return Err(MarketError::bad(
            "Name the inventory endpoint this is delivered into: +market/accept \
             <quote>=<vault>.",
        ));
    };
    if !mush_inventory::may_take(ctx.w, ctx.actor, destination) || destination == matter.source() {
        return Err(MarketError::NoStanding(NO_SUCH_QUOTE));
    }
    if let Some(gate) = gate {
        gate.admit(
            ctx.w,
            ctx.actor,
            &listing.market,
            Some(destination),
            presence,
        )
        .map_err(|r| MarketError::bad(r.line))?;
        // Doc 48e (exchange G15): the destination takes delivery at this venue at all.
        gate.receives_at(ctx.w, &listing.market, destination)
            .map_err(|r| MarketError::bad(r.line))?;
        // Doc 39 cut IN.2: a lot-transfer sale hands one identified lot over whole, so it
        // may land in a governed endpoint too, the capacity pre-check below its gate.
        if gate.governed(ctx.w, destination)
            && !(matches!(matter, LotMatter::Draw { .. })
                && gate.port_seller(ctx.w, &listing.market, &listing.seller))
            && !matches!(matter, LotMatter::Hold { lot: Some(_), .. })
        {
            return Err(MarketError::bad(PORT_ONLY_ENDPOINT));
        }
    }
    // ---- the capacity pre-check (doc 18 §4.3 "The capacity function") ----
    if let Some(capacity) = crate::module::capacity_provider(ctx.w)
        && let Some(plan) = capacity.plan(ctx.w, destination)
    {
        if !plan.within_bounds() {
            return Err(MarketError::bad(CAPACITY_UNREADABLE));
        }
        let mut read_pool = |c: &mush_core::CanonicalId| {
            crate::lot::held_balance(ctx, destination, c).map_err(|()| CapacityReadError)
        };
        match capacity.check(&plan, matter.commodity(), q.quantity, &mut read_pool) {
            Ok(()) => {}
            Err(CapacityRefusal::Refused { line, .. }) => return Err(MarketError::bad(line)),
            Err(CapacityRefusal::Unreadable) => {
                return Err(MarketError::bad(CAPACITY_UNREADABLE));
            }
        }
    }
    // Doc 48e (exchange G2): a hold-backed sale settles on the same fact, so somebody must
    // answer it, or the buyer's money would only ever come back at the window.
    if matches!(matter, LotMatter::Hold { .. })
        && !mush_economy::has_fact_provider(ctx.w, crate::store::NS)
    {
        return Err(MarketError::bad(UNDELIVERABLE));
    }
    // ---- a Draw: the storefront holds it, and its fact can be answered ----
    if let LotMatter::Draw { source, commodity } = matter {
        let stocked = crate::lot::pool_available(ctx, *source, commodity)
            .is_ok_and(|available| available >= q.quantity);
        if !stocked || !mush_economy::has_fact_provider(ctx.w, crate::store::NS) {
            tracing::info!(
                quote = q.id.0,
                stocked,
                "market: a drawn purchase was refused undeliverable"
            );
            return Err(MarketError::bad(UNDELIVERABLE));
        }
    }
    Ok(destination)
}

/// **Ask again for a Draw's hand-over** (doc 18 §4.4, D-18-32; cut IC7, F11): re-stage
/// a taken-up Draw quote whose goods have not been seen to move, under the same
/// contract key with byte-identical parameters — the same request to the driver, so a
/// re-stage after a landing replays as a HIT and one after a refused prepare is
/// prepared again. Public because IC11's executor re-stages through it.
///
/// - `Ok(None)` — not a re-stageable Draw at all (not the actor's quote, not activated,
///   not a Draw, already drawn or settled, no contract, or the contract not `Active`):
///   the caller falls through to [`accept_at`] and its existing answers;
/// - `Err(DRAW_TOO_LATE)` — past the cutoff `draw_by` (real clock): the leg would not be
///   offered at drain anyway;
/// - `Err(<the undeliverable line>)` — the leg could not be staged;
/// - `Ok(Some(contract))` — staged.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn restage_draw(ctx: &mut Ctx<'_>, id: QuoteId) -> Result<Option<ContractId>, MarketError> {
    let Some(q) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote(id).cloned())
    else {
        return Ok(None);
    };
    if q.buyer != PrincipalId::Object(ctx.actor)
        || !q.activated
        || q.drawn_at.is_some()
        || q.settled.is_some()
    {
        return Ok(None);
    }
    let (Some(lot), Some(contract)) = (q.lot.clone(), q.contract) else {
        return Ok(None);
    };
    // Doc 48e (exchange G2; 48d M-05): a hold-backed sale's Consume is re-staged as a Draw is.
    let (PaidKind::Draw | PaidKind::Hold, Some(draw_by)) = (lot.kind, lot.draw_by) else {
        return Ok(None);
    };
    let active = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().contract(contract).map(|c| c.state))
        .is_some_and(|state| matches!(state, ContractState::Active));
    if !active {
        return Ok(None);
    }
    if ctx.w.now() > draw_by {
        return Err(MarketError::bad(DRAW_TOO_LATE));
    }
    if !crate::lot::stage(ctx, &paid_leg(&q, &lot, contract)) {
        return Err(MarketError::bad(UNDELIVERABLE));
    }
    Ok(Some(contract))
}

/// Take `quantity` off a listing, deleting it when it is exhausted.
///
/// **A standing bid is never deleted here** (doc 18 cut IC10, lead 2h-i): a sale into it
/// writes it back at `quantity − sold`, **including 0** — the exhausted bid stands, not
/// buying, as the readiness report's exhausted marker, and a refund restores it.
///
/// **A `Supply::Lot` listing is always exhausted by one sale** (E7r2 P1).
/// `ReservationBook::checked_consume` settles a hold **whole** — it is one record with
/// one amount, not a running counter — so the listing's reservation is gone the moment
/// any quantity is bought, and a surviving listing would advertise a hold that no
/// longer exists: the next buyer would pay, and the matter leg would refuse with their
/// money in force. `settle_sale` gives the seller the unsold remainder back as its own
/// tranche-rooted lot instead, and the seller re-lists it.
fn commit_quantity(ctx: &mut Ctx<'_>, listing: &Listing, quantity: u64) {
    // Doc 48e (exchange G2; 48d C-01): a hold-backed listing is lapsed here, not deleted. Its
    // hold is named by the listing, so a deleted one left a refunded sale's hold with no record
    // anyone could release it by. Lapsed, it is in no projection and takes no quote; once the
    // Consume lands the hold reads gone and the sweep deletes it, and if the sale refunds
    // instead, the holder's release (a player's, through the port tick) gives the lot back.
    if listing.source.lot().is_some() {
        put_listing(
            ctx,
            Listing {
                expires: EconomicDeadline {
                    clock: EconomicClock::RealUtc,
                    at: ctx.w.now(),
                },
                revision: listing.revision.saturating_add(1),
                ..listing.clone()
            },
        );
        return;
    }
    let left = listing.quantity.saturating_sub(quantity);
    // Doc 48 cut EX.1a: a personal bid drawn to nothing holds nothing more, so it goes
    // (no house readiness report reads a player's exhausted marker).
    if left == 0 && (!listing.source.is_wanted() || listing.is_personal()) {
        crate::store::del_listing(ctx, listing.id);
        return;
    }
    put_listing(
        ctx,
        Listing {
            quantity: left,
            revision: listing.revision.saturating_add(1),
            ..listing.clone()
        },
    );
}

/// Spend (`sign` = 1) or return (`sign` = -1) a maker's per-window budgets for one
/// deal, rolling the window forward first when it has lapsed.
///
/// Every budget in doc 10 7A is exhaustible, and exhaustible means *consumed by use*:
/// `volume_used` takes the whole trade, `loss_used` takes what the sale books against
/// the catalogue's own reference price (a sale **above** baseline books nothing). Both
/// saturate at zero on the way back, so a return can never mint budget.
///
/// **Both legs read the same denormalized number** (independent verify fold, M5). The
/// loss used to be recomputed from the catalogue's *live* `baseline` on the spend and
/// again on the return, while only `price` and `quantity` were on the quote — so any
/// pack reload in between made the return differ from the spend in whichever direction
/// the baseline moved. `Quote.booked_loss` is what the deal booked, and it is what the
/// deal gives back.
fn charge_budgets(ctx: &mut Ctx<'_>, q: &Quote, sign: i64) {
    let Some(source) = q.source else {
        return;
    };
    let Some(maker) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.source(source).cloned())
    else {
        return;
    };
    let Some(total) = q.checked_total().map(Amount::minor) else {
        return;
    };
    let loss = q.booked_loss.minor().max(0);
    let now = ctx.w.now();
    let rolled = maker.rolled(now);
    let next = crate::record::MarketSource {
        volume_used: Amount::from_minor(
            rolled
                .volume_used
                .minor()
                .saturating_add(total.saturating_mul(sign))
                .max(0),
        ),
        loss_used: Amount::from_minor(
            rolled
                .loss_used
                .minor()
                .saturating_add(loss.saturating_mul(sign))
                .max(0),
        ),
        revision: rolled.revision.saturating_add(1),
        ..rolled
    };
    crate::store::put_source(ctx, next);
}

/// Put `quantity` back on a listing whose deal did not complete.
fn restore_quantity(ctx: &mut Ctx<'_>, q: &Quote) {
    let Some(listing) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(q.listing).cloned())
    else {
        // The listing was exhausted and deleted. Restoring it would re-mint a
        // document the vendor never asked for, so the goods simply return to stock
        // the way they left it: the vendor lists them again. Nothing is lost that the
        // vendor did not already have.
        return;
    };
    // Doc 48 cut EX.1a: a personal bid is not restored. The refund returned the sale's
    // escrow to the bidder's available balance, not to the bid's hold, so the intake it
    // would restore is no longer backed.
    if listing.is_personal() && listing.source.is_wanted() {
        return;
    }
    // Doc 48e (exchange G2): a hold-backed listing was lapsed whole at activation, never
    // decremented; its hold is released to its holder, so nothing is restored.
    if listing.source.lot().is_some() {
        return;
    }
    put_listing(
        ctx,
        Listing {
            quantity: listing.quantity.saturating_add(q.quantity),
            revision: listing.revision.saturating_add(1),
            ..listing
        },
    );
}

/// **The purchase contract**: money for goods, and no new settlement machinery.
///
/// One outcome row, exact payouts summing to the escrowed total (D-E6-6, answer 7),
/// and a deterministic condition set so nobody's word settles a shop purchase — the
/// journal's own state does.
#[allow(clippy::too_many_arguments)]
fn purchase_spec(
    q: &Quote,
    listing: &Listing,
    total: Amount,
    payouts: Vec<PayoutShare>,
    representation: Representation,
    buyer_account: mush_economy::AccountId,
    now: i64,
    draw: Option<(QuoteId, i64)>,
) -> ContractSpec {
    // Doc 48 cut EX.2 (Q-48-7): an asset sold for itself, now, is the one asset sale every
    // venue writes.
    if let (None, Representation::Asset, Some(object)) = (draw, representation, listing.object)
        && !matches!(listing.source, Supply::Procurement { .. })
    {
        return asset_sale_spec(&AssetSaleTerms {
            name: SmolStr::new(format!("market purchase #{}", q.id.0)),
            outcome: SmolStr::new_static("delivered"),
            object,
            seller: listing.seller.clone(),
            seller_account: payouts.first().map_or(buyer_account, |p| p.to),
            buyer: q.buyer.clone(),
            buyer_account,
            price: total,
            // Doc 48 cut EX.4: every row but the seller's (the venue's cut and levy).
            others: payouts
                .iter()
                .skip(1)
                .filter_map(|p| match p.share {
                    Share::Exact(amount) => Some((p.to, amount)),
                    _ => None,
                })
                .collect(),
            deadline: now.saturating_add(DEAL_WINDOW_SECS),
            // Doc 48 cut EX.2 (Q-48-52): it settles only on the state the quote priced.
            facts: q
                .observed
                .state
                .map(|digest| asset_state_fact(object, digest))
                .into_iter()
                .collect(),
        });
    }
    // Doc 18 cut IC7: a Draw sale's window is `DRAW_WINDOW_SECS` (real), and every
    // other sale's is `DEAL_WINDOW_SECS`, exactly as before.
    let deadline_at = match draw {
        Some((_, accepted_at)) => accepted_at.saturating_add(DRAW_WINDOW_SECS),
        None => now.saturating_add(DEAL_WINDOW_SECS),
    };
    // `Procurement` carries its **lead time as a `Before` deadline** (§5.4): the
    // delivery must land inside it, and past it the row stops holding and the
    // contract's own expiry refunds. Everything else is an immediate sale whose one
    // condition is the deal window itself.
    let (conditions, deliverables) = match (&listing.source, representation, listing.object) {
        // **A Draw sale settles only on proof the matter moved** (doc 18 §4.3, cut IC7,
        // L1): the window, and the `market.lot.drawn` fact the market answers from the
        // durable receipt the Draw writes in its own bundle. A Draw refused at prepare
        // writes none, so the fact stays unsatisfied, the contract never settles, and
        // its `Expiry::Refund` returns the escrow at the window with no page — nothing
        // is paid for nothing (§9 risk 3, closed for the Draw).
        _ if draw.is_some() => (
            vec![
                TypedCondition::Before {
                    deadline: EconomicDeadline {
                        clock: EconomicClock::RealUtc,
                        at: deadline_at,
                    },
                },
                TypedCondition::Fact {
                    fact: mush_economy::ExternalRef {
                        provider: SmolStr::new_static(crate::store::NS),
                        kind: SmolStr::new_static(crate::record::FACT_LOT_DRAWN),
                        id: SmolStr::new(draw.map_or_else(String::new, |(quote, at)| {
                            crate::lot::draw_fact_id(quote, at)
                        })),
                        revision: None,
                    },
                },
            ],
            Vec::new(),
        ),
        (Supply::Procurement { lead }, _, _) => {
            (vec![TypedCondition::Before { deadline: *lead }], Vec::new())
        }
        _ => (
            vec![TypedCondition::Before {
                deadline: EconomicDeadline {
                    clock: EconomicClock::RealUtc,
                    at: now.saturating_add(DEAL_WINDOW_SECS),
                },
            }],
            Vec::new(),
        ),
    };
    let when: Vec<usize> = (0..conditions.len()).collect();
    let asset_consequences: Vec<usize> = (0..deliverables.len()).collect();
    let evidence: Vec<EvidenceKind> = conditions
        .iter()
        .map(|c| match c {
            TypedCondition::TitleHeld { .. } => EvidenceKind::TitleHeld,
            TypedCondition::After { .. } => EvidenceKind::After,
            TypedCondition::DepositInto { .. } => EvidenceKind::DepositInto,
            TypedCondition::Fact { .. } => EvidenceKind::Fact,
            TypedCondition::Attestation { .. } => EvidenceKind::Attestation,
            TypedCondition::Before { .. } => EvidenceKind::Before,
        })
        .collect();
    ContractSpec {
        name: SmolStr::new(format!("market purchase #{}", q.id.0)),
        scope: None,
        parties: vec![listing.seller.clone()],
        considerations: vec![ConsiderationSpec {
            account: buyer_account,
            amount: total,
        }],
        outcomes: vec![OutcomeTerms {
            name: SmolStr::new_static("delivered"),
            when,
            payouts,
            expense_treatment: mush_economy::ExpenseTreatment::None,
            asset_consequences,
        }],
        remainder_to: buyer_account,
        conditions,
        // **No adjudicator.** Nobody's word settles a shop purchase: the journal's own
        // title and time state does, which is what makes it deterministic.
        adjudicator: None,
        evidence,
        deadline: Some(EconomicDeadline {
            clock: EconomicClock::RealUtc,
            at: deadline_at,
        }),
        // An uncompleted purchase simply refunds: nothing was taken, so there is
        // nothing to forfeit.
        on_expiry: Expiry::Refund,
        visibility: EconomicVisibility::Parties,
        roles: ContractRoles {
            author: Some(q.buyer.clone()),
            payer: Some(q.buyer.clone()),
            representative: None,
            facilitator: None,
        },
        deterministic: true,
        deliverables,
    }
}

// ---- doc 48 cut EX.2: one asset sale --------------------------------------------

/// **One asset sale's terms** (doc 48 cut EX.2, Q-48-7): what the market's asset arm, the
/// Co-op buyout (`tacsim::port::buyout`) and the recovery houses' resale
/// (`tacsim::port::house_sale`) each hand [`asset_sale_spec`]. Before EX.2 the contract was
/// written out three times, by hand, in the three places.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AssetSaleTerms {
    /// The contract's name: attribution only, never what marks a sale live.
    pub name: SmolStr,
    /// The one outcome's name.
    pub outcome: SmolStr,
    /// The titled object sold.
    pub object: ObjId,
    /// Who holds its title and sells it: the contract's one party.
    pub seller: PrincipalId,
    /// Where the whole price is paid.
    pub seller_account: mush_economy::AccountId,
    /// Who buys it: the issuer, the author and the payer.
    pub buyer: PrincipalId,
    /// What the price is escrowed from, and any remainder returned to.
    pub buyer_account: mush_economy::AccountId,
    /// The price, the whole of it.
    pub price: Amount,
    /// Doc 48 cut EX.4: who besides the seller is paid out of the price (a venue's cut and levy),
    /// each exactly; the seller is paid the rest.
    pub others: Vec<(mush_economy::AccountId, Amount)>,
    /// When the deal lapses (real seconds); past it the escrow is refunded.
    pub deadline: i64,
    /// Settlement conditions after the title and the window, each a deterministic fact
    /// (EX.2's hull-state pin is one).
    pub facts: Vec<mush_economy::ExternalRef>,
}

/// **The one asset sale** (doc 48 cut EX.2, Q-48-7; D-18-21's shape): the buyer issues and
/// pays, the price escrowed from their account and paid whole to the seller's; the title
/// passes seller → buyer at settlement, which needs the seller still holding it, the
/// window still open and every listed fact true. Deterministic: nobody's word settles it.
/// Past the window the escrow is refunded. Pure, so its shape is tested without a world.
#[must_use]
pub fn asset_sale_spec(sale: &AssetSaleTerms) -> ContractSpec {
    let window = EconomicDeadline {
        clock: EconomicClock::RealUtc,
        at: sale.deadline,
    };
    let mut conditions = vec![
        TypedCondition::TitleHeld {
            object: sale.object,
            by: sale.seller.clone(),
        },
        TypedCondition::Before { deadline: window },
    ];
    let mut evidence = vec![EvidenceKind::TitleHeld, EvidenceKind::Before];
    for fact in &sale.facts {
        conditions.push(TypedCondition::Fact { fact: fact.clone() });
        evidence.push(EvidenceKind::Fact);
    }
    ContractSpec {
        name: sale.name.clone(),
        // `None`: the buyer is the issuer, so the seller's issuer cap is untouched.
        scope: None,
        parties: vec![sale.seller.clone()],
        considerations: vec![ConsiderationSpec {
            account: sale.buyer_account,
            amount: sale.price,
        }],
        outcomes: vec![OutcomeTerms {
            name: sale.outcome.clone(),
            when: (0..conditions.len()).collect(),
            payouts: {
                let taken = sale
                    .others
                    .iter()
                    .fold(0_i64, |sum, (_, a)| sum.saturating_add(a.minor()));
                let mut rows = vec![PayoutShare {
                    to: sale.seller_account,
                    share: Share::Exact(Amount::from_minor(
                        sale.price.minor().saturating_sub(taken).max(0),
                    )),
                }];
                rows.extend(sale.others.iter().map(|(to, amount)| PayoutShare {
                    to: *to,
                    share: Share::Exact(*amount),
                }));
                rows
            },
            expense_treatment: mush_economy::ExpenseTreatment::None,
            asset_consequences: vec![0],
        }],
        remainder_to: sale.buyer_account,
        conditions,
        adjudicator: None,
        evidence,
        deadline: Some(window),
        on_expiry: Expiry::Refund,
        visibility: EconomicVisibility::Parties,
        roles: ContractRoles {
            author: Some(sale.buyer.clone()),
            payer: Some(sale.buyer.clone()),
            representative: None,
            facilitator: None,
        },
        deterministic: true,
        // **Both parties must have accepted** before title moves (D-E3-12), E4b2's own rule
        // on a `TitleTransfer`.
        deliverables: vec![Deliverable::TitleTransfer {
            object: sale.object,
            from: sale.seller.clone(),
            to: sale.buyer.clone(),
        }],
    }
}

/// **Whether a person's titled-object listing still stands with the game** (doc 48 cut EX.2):
/// the asset-sale seam admits the object for its seller now, as the listing's own entry (her
/// hold still empty, no governed core fitted, nothing in flight). Asked at every quote and
/// purchase, as the digest is; any other listing answers `true`.
fn asset_admitted(ctx: &Ctx<'_>, listing: &Listing) -> bool {
    let Some(object) = listing.object.filter(|_| listing.is_personal()) else {
        return true;
    };
    crate::module::asset_sale(ctx.w)
        .and_then(|seam| seam.admit(ctx, object, &listing.seller))
        .is_some_and(|admitted| admitted.is_ok_and(|entry| entry == listing.catalog))
}

/// **Whether `c` sells `object`'s title by its holder `owner`** (doc 48 cut EX.2, Q-48-52):
/// live (past its draft, not terminal), passing `object`'s title from `owner`, with `owner` a
/// party that has accepted it as it stands. Keyed on the contract's shape, never its name. The
/// bay refuses strip, scrap and fit while one stands (`tacsim::port::bay_work`), and
/// `+market/post` refuses to list it again.
///
/// Doc 48e (48d C-06): the holder's own acceptance is what makes it a sale. A contract anyone
/// drafts and offers naming someone else's hull is no sale: it would never settle (settlement
/// checks the giver holds the title), and before this rule it locked the holder out of the
/// exchange and the bay with nothing they could cancel. The house's `is_sale_of` has the shape.
#[must_use]
pub fn sells_title_of(
    c: &mush_economy::EconomicContract,
    object: ObjId,
    owner: &PrincipalId,
) -> bool {
    !matches!(c.state, ContractState::Draft)
        && !c.state.is_terminal()
        && c.consent.parties.contains(owner)
        && c.accepted_by(owner)
        && c.consent.terms.deliverables.iter().any(|d| {
            matches!(d, Deliverable::TitleTransfer { object: o, from, .. }
                if *o == object && from == owner)
        })
}

/// **The digest of a listing's titled object's state** (doc 48 cut EX.2), from the
/// composition's asset-sale seam: `None` for a listing that conveys no object, an object the
/// seam does not know, or no seam.
#[must_use]
pub fn asset_state(w: &mush_core::World, listing: &Listing) -> Option<u64> {
    let object = listing.object?;
    crate::module::asset_sale(w)?.state_digest(w, object)
}

/// The `market.asset.state` fact a sale pinned to `object` at `digest` settles on.
#[must_use]
pub fn asset_state_fact(object: ObjId, digest: u64) -> mush_economy::ExternalRef {
    mush_economy::ExternalRef {
        provider: SmolStr::new_static(crate::store::NS),
        kind: SmolStr::new_static(crate::record::FACT_ASSET_STATE),
        id: SmolStr::new(format!("{}/{digest}", object.0)),
        revision: None,
    }
}

/// **Whether `object` is on sale** (doc 48 cut EX.2, Q-48-52: the bay's lock): a listing
/// names it, or a live contract sells its title.
#[must_use]
pub fn asset_on_sale(w: &mush_core::World, object: ObjId) -> bool {
    w.module_state::<MarketStore>()
        .is_some_and(|s| s.listings.values().any(|l| l.object == Some(object)))
        || live_title_sale(w, object).is_some()
}

/// **The live sale of `object`'s title by its holder, if any** ([`sells_title_of`]), among the
/// holder's own live contracts. An object with no live title has no sale.
#[must_use]
pub fn live_title_sale(w: &mush_core::World, object: ObjId) -> Option<ContractId> {
    let snapshot = w.module_state::<EconomyStore>()?.snapshot();
    let owner = snapshot.asset(object)?.title_owner.clone();
    snapshot
        .contracts_of(&owner, false)
        .find(|c| sells_title_of(c, object, &owner))
        .map(|c| c.id)
}

// ---- +market/sell: the player-side offer to a vendor ------------------------

/// **`+market/sell <obj>=<vendor>`** — the player-side offer, on E6b's fence
/// consign/immediate shape (B5).
///
/// The vendor buys **custody** at its declared `buy_permille` of the catalogue
/// baseline: the deliverable is a `DepositInto` and there is no `TitleTransfer`
/// anywhere in the template, so the seller's title record and any dispute on it
/// survive the sale untouched (D-E6-10 generalized). The vendor accepts first, which
/// is what places the escrow (D-E6-9: money is committed before the goods move).
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn sell(
    ctx: &mut Ctx<'_>,
    instrument: &InstrumentId,
    object: ObjId,
    vendor_id: crate::ids::VendorId,
) -> Result<ContractId, MarketError> {
    // Doc 47 CO.13: a governed core's title is a managed title, which this custody-only sale
    // would leave with the seller while the vendor holds the core. It is sold with its title by
    // its own closed family, never here.
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|s| s.is_managed_core(object))
    {
        return Err(MarketError::bad(MANAGED_CORE_SALE));
    }
    let seller = ctx.actor;
    let Some(vendor) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.vendor(vendor_id).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_VENDOR));
    };
    if !crate::api::is_staff(ctx.w, seller) && !crate::api::may_list_vendor(ctx.w, seller, &vendor)
    {
        return Err(MarketError::NoStanding(NO_SUCH_VENDOR));
    }
    if !vendor.is_trading() {
        return Err(MarketError::NoStanding(NO_SUCH_VENDOR));
    }
    // Doc 18 §4.3 (cut IC7): the presence gate, in its own words, before anything is
    // escrowed. No gate is the pre-IC7 behaviour exactly.
    if let Some(gate) = crate::module::venue_gate(ctx.w) {
        gate.admit(
            ctx.w,
            seller,
            &vendor.market,
            None,
            crate::module::Presence::Here,
        )
        .map_err(|r| MarketError::bad(r.line))?;
    }
    // The seller must actually be holding it — a world fact, not a gated one, exactly
    // as E6b's fence asks it.
    if ctx.w.get(object).and_then(|o| o.location) != Some(seller) {
        return Err(MarketError::NoStanding("No such asset."));
    }
    let Some(catalog) = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().asset(object).and_then(|a| a.catalog.clone()))
    else {
        return Err(MarketError::bad(
            "That has no catalog entry, so no vendor can put a price on it.",
        ));
    };
    let Some(entry) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&catalog).cloned())
    else {
        return Err(MarketError::bad(
            "That has no catalog entry, so no vendor can put a price on it.",
        ));
    };
    let Some(baseline) = entry.baseline.filter(|b| b.minor() > 0) else {
        return Err(MarketError::bad(
            "That has no reference price, so no vendor can put a price on it.",
        ));
    };
    let scaled = i128::from(baseline.minor())
        .checked_mul(i128::from(vendor.buy_permille))
        .map(|n| n / 1_000)
        .and_then(|n| i64::try_from(n).ok())
        .ok_or_else(|| MarketError::bad("That vendor cannot price that item."))?;
    let offer = Amount::from_minor(scaled);
    if offer.minor() <= 0 {
        return Err(MarketError::bad("That vendor is not buying that."));
    }
    let Some(seller_account) = principal_account(ctx, instrument, &PrincipalId::Object(seller))
    else {
        return Err(MarketError::bad(
            "You need an account before a vendor can pay you.",
        ));
    };
    // **One object is one standing offer, and one seller holds a bounded number against
    // one shop** (independent verify fold, M9). The vendor escrows first (D-E6-9) and
    // the seller never accepts, so N offers on the same object all sat `Offered` with N
    // vendor holds standing: the economy's own duplicate-deposit lock is taken at
    // *activation*, which never arrived. At `buy_permille` of a high baseline that
    // froze a large share of a vendor's available balance for the whole deal window at
    // no cost to the offerer, and "a vendor that has run out simply cannot accept"
    // (M19, D-E6-15) then reads as insolvency to every honest buyer. It is the
    // per-buyer quote cap's shape, asked of the seller's own standing offers.
    let standing = standing_sells(ctx, seller, object, &vendor);
    if standing.duplicate {
        return Err(MarketError::bad(
            "You have already offered that to this vendor; the offer still stands.",
        ));
    }
    if standing.open >= MAX_OPEN_SELLS_PER_VENDOR {
        return Err(MarketError::bad(
            "You have as many offers standing with that vendor as it takes at once; let one \
             complete or cancel it.",
        ));
    }
    let now = ctx.w.now();
    let spec = ContractSpec {
        name: SmolStr::new(format!("market sale #{}", object.0)),
        scope: None,
        parties: vec![PrincipalId::Organization(vendor.org)],
        considerations: vec![ConsiderationSpec {
            account: vendor.account,
            amount: offer,
        }],
        outcomes: vec![OutcomeTerms {
            name: SmolStr::new_static("sold"),
            when: vec![0],
            payouts: vec![PayoutShare {
                to: seller_account,
                share: Share::Exact(offer),
            }],
            expense_treatment: mush_economy::ExpenseTreatment::None,
            asset_consequences: Vec::new(),
        }],
        remainder_to: vendor.account,
        conditions: vec![TypedCondition::DepositInto {
            object,
            vault: vendor.vault,
        }],
        adjudicator: None,
        evidence: vec![EvidenceKind::DepositInto],
        deadline: Some(EconomicDeadline {
            clock: EconomicClock::RealUtc,
            at: now.saturating_add(DEAL_WINDOW_SECS),
        }),
        on_expiry: Expiry::Refund,
        visibility: EconomicVisibility::Parties,
        roles: ContractRoles {
            author: Some(PrincipalId::Object(seller)),
            payer: Some(PrincipalId::Organization(vendor.org)),
            representative: None,
            facilitator: None,
        },
        deterministic: true,
        // A vendor buys CUSTODY, never title (D-E6-10 generalized): no
        // `TitleTransfer` is ever in this template.
        deliverables: Vec::new(),
    };
    let contract = mush_economy::offer_contract(ctx, spec).map_err(MarketError::Contract)?;
    let vendor_principal = PrincipalId::Organization(vendor.org);
    match mush_economy::accept_contract_as(ctx, contract, &vendor_principal) {
        Ok(AcceptOutcome::Accepted { .. }) => {}
        Ok(AcceptOutcome::NeedsApproval(_)) | Err(_) => {
            let _ = mush_economy::cancel_contract(ctx, contract);
            return Err(MarketError::bad(
                "That vendor cannot pay for it right now. Nothing was agreed.",
            ));
        }
    }
    Ok(contract)
}

/// What one seller already has standing against one vendor.
struct StandingSells {
    /// Whether one of them already names this very object.
    duplicate: bool,
    /// How many there are.
    open: usize,
}

/// Count one seller's non-terminal `+market/sell` offers against one vendor, and say
/// whether any of them already names `object` (independent verify fold, M9).
///
/// A `+market/sell` contract self-identifies with no market record at all: the seller
/// is its issuer and its one condition is a `DepositInto` naming that vendor's vault.
/// Bounded by the economy's own contract population, which its
/// `MAX_OPEN_CONTRACTS_PER_ISSUER` and `MAX_LIVE_CONTRACTS_PER_PARTY` caps already walk
/// the same way.
fn standing_sells(ctx: &Ctx<'_>, seller: ObjId, object: ObjId, vendor: &Vendor) -> StandingSells {
    let issuer = PrincipalId::Object(seller);
    let mut out = StandingSells {
        duplicate: false,
        open: 0,
    };
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return out;
    };
    for c in store
        .snapshot()
        .live_contracts()
        .filter(|c| !c.state.is_terminal() && c.issuer == issuer)
    {
        for condition in &c.consent.conditions {
            if let TypedCondition::DepositInto { object: o, vault } = condition
                && *vault == vendor.vault
            {
                out.open = out.open.saturating_add(1);
                out.duplicate = out.duplicate || *o == object;
            }
        }
    }
    out
}

// ---- doc 18 cut IC10: the lot sell arm — a sale into a standing bid ---------

/// The house is not buying: a closed vendor, an untradeable organization or an exhausted
/// bid (doc 18 cut IC10).
pub const NOT_BUYING: &str = "That house is not buying that, so nothing was sold.";
/// The bid's deadline has passed (cut IC10).
pub const BID_LAPSED: &str = "That bid has lapsed, so nothing was sold.";
/// More than the bid's remaining intake (cut IC10); `{remaining}` is filled in.
pub const OVER_INTAKE: &str = "That house wants only {remaining} more, so nothing was sold.";
/// A grade-floored bid: pool stock carries no grade (cut IC10).
pub const GRADED_BID: &str =
    "That house buys graded lots only, and pooled stock carries no grade, so nothing was sold.";
/// **A port house takes none of the seller's lots of a good in the condition they are** (doc 48
/// unit PL.8, the gate's `house_takes`): a workshop's part bid takes no worn part, which goes to
/// scrap.
pub const NOT_AS_HELD: &str =
    "That house does not buy that in the condition you hold it, so nothing was sold.";
/// The seller already has an authoritative submission queued this step (cut IC10, IC8's
/// `Ctx::authoritative_pending` seam): the deliver leg could not be staged.
pub const SELL_BUSY: &str =
    "You have an order still being handled; try again in a moment. Nothing was sold.";
/// The engine's authoritative submit queue is full (doc 18 cut IC14 row 2): other
/// actors' submissions fill the engine's queue, so the deliver leg could not be staged;
/// `SELL_BUSY` would tell a seller with nothing pending that they had something
/// pending. Checked before any contract, as `SELL_BUSY` is (owner voice, cut IC14 O1).
pub const SELL_QUEUE_FULL: &str =
    "The exchange is busy right now; try again in a moment. Nothing was sold.";
/// The remedy line `+market/sell`'s lot arm sends after the sale line (doc 18 cut IC14
/// row 2; lead ruling L2): a leg the engine dropped is re-staged by `+market/accept`.
/// `{quote}` is the sale's quote id, its digits only (owner voice, cut IC14 O1).
pub const SELL_REMEDY: &str = "If the hand-over stalls, +market/accept {quote} asks again.";
/// No endpoint named and none the gate can place (cut IC10).
pub const NAME_SOURCE: &str =
    "Name the inventory endpoint the goods leave from: +market/sell <listing>=<qty> from=<vault>.";
/// A port house buys only out of a governed (berthed) hold (cut IC10).
pub const HOLD_ONLY_SOURCE: &str =
    "That house buys only out of a hold berthed at its counter, so nothing was sold.";
/// The goods lie in a vault that is not the seller's, who would be paid for them. Said only to an
/// actor who may take from the vault.
pub const NOT_SELLERS_GOODS: &str = "You sell only your own goods into a bid: sell an \
     organization's with +market/post <lot> price=<n> as=<org>.";
/// The sale's settlement cannot be built or answered here (cut IC10).
pub const UNSETTLEABLE: &str = "That sale cannot be settled here right now, so nothing was sold.";
/// The house cannot fund the whole sale (cut IC10).
pub const UNFUNDED: &str = "That house cannot pay for that right now, so nothing was sold.";
/// The source pool could not be read — refused, never read as zero (cut IC10).
pub const SOURCE_UNREADABLE: &str =
    "That endpoint's stock cannot be read right now, so nothing was sold.";
/// Over-selling (cut IC10); `{held}` and `{qty}` are filled in.
pub const SELL_SHORT: &str =
    "You have {held} of that there to sell, not {qty}, so nothing was sold.";
/// The seller's own acceptance needs an approval (cut IC10).
pub const SELL_NEEDS_APPROVAL: &str =
    "That sale needs an approval your account rule has not granted yet. Nothing was agreed.";
/// The buyer's own acceptance needs an approval (cut IC7's text, a const since doc 20b
/// RK-1).
pub const BUY_NEEDS_APPROVAL: &str =
    "That purchase needs an approval your account rule has not granted yet. Nothing was agreed.";
/// A party's own acceptance could not place its escrow: the account has too little
/// available, posted or already held (doc 20b RK-1; the buyer's usual refusal, which
/// read as [`BUY_NEEDS_APPROVAL`] before).
pub const CANNOT_COVER: &str =
    "Your account does not have enough available to cover that. Nothing was agreed.";
/// The buyer's own acceptance failed for any other reason (doc 20b RK-1).
pub const BUY_NOT_AGREED: &str = "That purchase cannot be agreed right now. Nothing was agreed.";
/// The seller's own acceptance failed for any other reason (doc 20b RK-1).
pub const SELL_NOT_AGREED: &str = "That sale cannot be agreed right now. Nothing was agreed.";

/// Refuses for the moment while the ledger must read whether the next posting's key was used.
fn key_decided(ctx: &mut Ctx<'_>) -> Result<(), MarketError> {
    match mush_economy::decide_next_key(ctx) {
        Err(mush_economy::EconomyError::RetryShortly) => Err(MarketError::bad(SELL_QUEUE_FULL)),
        // A frozen economy is refused by the check of the money, in its own words.
        _ => Ok(()),
    }
}

/// **The line a party hears when their own acceptance is refused** (doc 20b RK-1):
/// an escrow the account cannot fund is [`CANNOT_COVER`]; anything else is `other`,
/// with the economy's own refusal logged for the operator. A `NeedsApproval` outcome
/// is not a refusal and never reaches here.
fn own_accept_refusal(
    e: &mush_economy::ContractError,
    quote: QuoteId,
    other: &'static str,
) -> &'static str {
    use mush_economy::{ContractError, EconomyError};
    match e {
        ContractError::Refused(
            EconomyError::InsufficientAvailable(_) | EconomyError::CreditViolation(_),
        ) => CANNOT_COVER,
        _ => {
            tracing::info!(
                quote = quote.0,
                error = %e,
                "market: a party's own acceptance was refused"
            );
            other
        }
    }
}
/// The house's acceptance (its escrow) failed (cut IC10).
pub const HOUSE_CANNOT_PAY: &str = "That house cannot pay for that right now. Nothing was agreed.";
/// The lot arm named a listing that is an ask, not a bid (cut IC10).
pub const SELLS_NOT_BUYS: &str =
    "That listing is for sale, not a bid; +market/sell sells only into a bid.";
/// The `+market/sell` grammar (cut IC10; doc 20 cut SM.5 adds the bare preview and
/// `=all`).
pub const SELL_USAGE: &str = "Usage: +market/sell <listing> to see what a bid takes, +market/sell <listing>=<qty>|all [from=<vault>] to sell into it, or +market/sell <object>=<vendor>.";
/// **The bare preview's first line** (doc 20 cut SM.5, §7.2): `{listing}`, `{name}`,
/// `{house}`, `{remaining}` (the bid's unfilled intake), `{price}`, `{held}`.
pub const SELL_PREVIEW: &str =
    "#{listing} {name}: {house} wants {remaining} more at {price} each; you hold {held} there.";
/// The preview's second line when `=all` would sell something: `{listing}`, `{take}`,
/// `{gross}`.
pub const SELL_PREVIEW_ALL: &str = "+market/sell {listing}=all sells {take} for {gross}.";
/// The preview's second line when `=all` would sell nothing.
pub const SELL_PREVIEW_NONE: &str = "+market/sell {listing}=all would sell nothing now.";
/// `=all` with nothing held at the source (doc 20 cut SM.5).
pub const SELL_NONE_HELD: &str = "You have none of that there to sell, so nothing was sold.";
/// Nothing is left to sell because what lies there is sold already and its hand-over is still to
/// come; `{qty}` is filled in.
pub const SELL_HANDED_OVER: &str = "You sold that already. {qty} of it is being handed over now, so there is nothing more to sell.";
/// The market's own sale line when no proceeds policy speaks (cut IC10). `{cuts}` is
/// `"; {label} {amount}"` per cut, and empty with none.
pub const SOLD_GENERIC: &str = "Sold {qty} × {name} to {shop} at {price} each: {gross}{cuts}; you receive {net} when the goods are in.";
/// A re-stage asked for after a sale's hand-over cutoff (cut IC10).
pub const DELIVER_TOO_LATE: &str =
    "That sale's hand-over window has closed; it lapses and the house is refunded. Nothing moved.";
/// A re-stage asked for after the leg already landed (doc 18 cut IC14 row 3; lead
/// ruling L3): the marker is written, the mirror has not swept it yet. Never "Nothing
/// moved" for goods that are in (owner voice, cut IC14 O1).
pub const DELIVER_LANDED: &str =
    "Those goods are already in the house's stores; the sale settles at the next sweep.";
/// A re-stage that cannot read the sale's marker (doc 18 cut IC14 row 3; lead ruling
/// L32): no lot supply, no marker or an unreadable applied family. Not "Nothing moved"
/// either, since it cannot know (owner voice, cut IC14 O1).
pub const DELIVER_UNCONFIRMED: &str =
    "That sale's hand-over cannot be checked right now; try again in a moment.";

/// A seller's `@contract/dispute` of their own sale into a bid (doc 18 cut IC14 row 7,
/// lead ruling L6; Q-18-64's default changed): refused, since the sale settles on the
/// goods' own marker and a dispute would only freeze the house's escrow and the bid's
/// intake (owner voice, cut IC14 O1).
pub const SALE_DISPUTE_REFUSED: &str = "A sale into a bid settles when the goods are in the \
     house's stores; ask staff if something is wrong with it.";

/// **The market's dispute veto** (doc 18 cut IC14 row 7, lead ruling L6): the
/// [`mush_economy::DisputeGuard`] a composition installs with
/// `EconomyModule::with_dispute_guard`. It refuses exactly one thing — the **seller**
/// of a sale into a bid (a [`PaidKind::Deliver`] quote) disputing that sale's
/// contract — with [`SALE_DISPUTE_REFUSED`]; every other contract, every other party,
/// and any world with no market store answers `None` (game-neutral). Staff's
/// `@contract/resolve` and an admin's dispute are never asked.
#[derive(Clone, Copy, Debug, Default)]
pub struct SaleDisputeGuard;

impl mush_economy::DisputeGuard for SaleDisputeGuard {
    fn refusal(
        &self,
        w: &mush_core::World,
        contract: &mush_economy::EconomicContract,
        party: &PrincipalId,
    ) -> Option<&'static str> {
        let store = w.module_state::<MarketStore>()?;
        let quote = store.quote(store.quote_of_contract(contract.id)?)?;
        let deliver = quote
            .lot
            .as_ref()
            .is_some_and(|lot| lot.kind == PaidKind::Deliver);
        (deliver && &quote.seller == party).then_some(SALE_DISPUTE_REFUSED)
    }
}

/// What one sale into a standing bid asks (doc 18 §4.3 "Bids that take real lots",
/// D-18-26; cut IC10).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BidSaleRequest {
    /// The bid listing.
    pub listing: ListingId,
    /// How much to sell into it.
    pub quantity: u64,
    /// The endpoint the goods leave from; `None` asks the presence gate
    /// (`VenueGate::endpoint_for` — in a port, the berthed hold).
    pub source: Option<mush_inventory::EndpointRef>,
    /// How the seller is present: `Here` for the typed verb, `Ship(hull)` for IC11's
    /// executor.
    pub presence: crate::module::Presence,
}

/// What one sale into a standing bid made (cut IC10).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BidSale {
    /// The sale contract (the house's escrow sits on it).
    pub contract: ContractId,
    /// The sale's quote (seller = the player, buyer = the house).
    pub quote: QuoteId,
    /// `price × quantity`.
    pub gross: Amount,
    /// The proceeds policy's cuts, frozen on the quote.
    pub cuts: Vec<crate::record::ProceedsCut>,
    /// What the seller receives: `gross − Σ cuts`, less the venue's cut and levy on a
    /// person's bid (doc 48e, exchange G4).
    pub net: Amount,
    /// The line the seller reads (the policy's, else [`SOLD_GENERIC`] filled in).
    pub line: String,
}

/// **Whether one sale into a bid's hand-over is still in flight** (doc 18 cut IC10,
/// lead ruling (d)): a Deliver quote, activated, unsettled, its contract non-terminal in
/// the economy's book, inside its cutoff, and its marker **not yet written** — read
/// exactly through `Ctx::action_state` on inventory's applied family, never the 60 s
/// mirror, so a landed leg is never subtracted twice. An unreadable marker counts as
/// pending, failing toward refusing a sale.
///
/// A **disputed** sale stays in flight past its cutoff (IC10 fixer, review F1): staff,
/// or the house's side, may `@contract/dispute` it (since doc 18 cut IC14 row 7 the
/// seller may not: [`SaleDisputeGuard`]), which freezes the house's escrow and the
/// bid's intake until staff or the parties resolve it, and the leg is no longer
/// offered. Its tonnes stay committed for as long
/// as the house's money is, so the same goods can never be sold a second time beside a
/// frozen sale; a resolution settles (stamped, so no longer pending) or refunds
/// (terminal, the bid restored).
pub(crate) fn delivery_pending(ctx: &impl Reads, q: &Quote) -> bool {
    let (Some(lot), Some(contract)) = (&q.lot, q.contract) else {
        return false;
    };
    if lot.kind != PaidKind::Deliver || !q.activated || q.settled.is_some() {
        return false;
    }
    let Some(state) = ctx
        .world()
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().contract(contract).map(|c| c.state))
    else {
        return false;
    };
    if state.is_terminal() {
        return false;
    }
    let disputed = matches!(state, ContractState::Disputed);
    if !disputed && lot.draw_by.is_none_or(|by| ctx.world().now() > by) {
        return false;
    }
    let Some(marker) = lot.marker.as_ref() else {
        return true;
    };
    let Some(families) = crate::module::lot_supply(ctx.world()) else {
        return true;
    };
    !matches!(ctx.record(&families.applied, marker), Ok(Some(_)))
}

/// **Who buys through a standing bid** (doc 18 cut IC10; doc 48 cut EX.1a): a house's
/// vendor row, paying from its available balance, or a personal bidder, paying from the
/// bid's own escrow.
enum BidBuyer {
    /// A staff-registered vendor organization's bid.
    House(Vendor),
    /// A personal bid (no vendor row).
    Personal,
}

/// The bid's buyer, and whether the actor may sell into it: a [`trading_buyer`], whose personal
/// bid is not the actor's own, and which, when private, names the actor (doc 48 cut EX.1a,
/// Q-48-5).
fn bid_buyer(w: &World, actor: ObjId, listing: &Listing) -> Result<BidBuyer, MarketError> {
    if listing.is_personal() {
        if mush_economy::acts_for(w, actor, &listing.seller) {
            return Err(MarketError::bad(
                crate::seller::OWN_LISTING.replace("{listing}", &listing.id.0.to_string()),
            ));
        }
        if listing
            .private_to
            .as_ref()
            .is_some_and(|to| *to != PrincipalId::Object(actor))
        {
            return Err(MarketError::bad(crate::seller::PRIVATE_TO_OTHER));
        }
    }
    trading_buyer(w, listing)
}

/// The bid's buyer, whoever sells into it: a house that trades, or a personal bidder who may
/// still trade.
fn trading_buyer(w: &World, listing: &Listing) -> Result<BidBuyer, MarketError> {
    if listing.is_personal() {
        if !crate::seller::personal_trading(w, listing) {
            return Err(MarketError::bad(crate::seller::BIDDER_NOT_BUYING));
        }
        return Ok(BidBuyer::Personal);
    }
    let Some(vendor) = w
        .module_state::<MarketStore>()
        .and_then(|s| s.vendor(listing.vendor).cloned())
    else {
        return Err(MarketError::bad(NOT_BUYING));
    };
    if !vendor.is_trading() || !crate::api::org_may_trade(w, vendor.org) {
        return Err(MarketError::bad(NOT_BUYING));
    }
    Ok(BidBuyer::House(vendor))
}

/// Whether a personal bid's destination takes delivery now: the bidder still holds `vault`, and
/// the gate lets it receive at the bid's market.
fn personal_bid_receives(
    w: &World,
    listing: &Listing,
    vault: mush_economy::VaultId,
) -> Result<(), MarketError> {
    if !crate::seller::bidder_holds_vault(w, &listing.seller, vault) {
        return Err(MarketError::bad(crate::seller::BIDDER_NOT_BUYING));
    }
    if let Some(gate) = crate::module::venue_gate(w) {
        gate.receives_at(w, &listing.market, mush_inventory::EndpointRef(vault))
            .map_err(|r| MarketError::bad(r.line))?;
    }
    Ok(())
}

/// How many whole units the bid's buyer can pay for at its price: from a house's available
/// balance, or from a personal bid's escrow (doc 48 cut EX.1a).
fn funded_units(w: &World, listing: &Listing, bidder: &BidBuyer) -> u64 {
    let price = listing.price.minor();
    let funds = match bidder {
        BidBuyer::House(vendor) => available_of(w, vendor.account),
        BidBuyer::Personal => escrow_of(w, listing),
    };
    match funds {
        Some(available) if price > 0 && available > 0 => {
            u64::try_from(available / price).unwrap_or(0)
        }
        _ => 0,
    }
}

/// **How many units a standing bid buys now, whoever sells into it** (B-492, B-493): what is
/// still wanted, as far as the buyer can pay, and nothing when a sale into it is refused to
/// everybody. It is [`bid_take`]'s own check without a seller. A house pays for all its bids from
/// one account, so a sale into one of them can lower another's. A person's bid counts no more
/// than their store holds when it is empty: what lies in it is theirs alone to know, so a sale
/// may still be refused for room.
#[must_use]
pub fn bid_units(w: &World, listing: &Listing) -> u64 {
    let Supply::Wanted {
        vault,
        commodity,
        min_grade,
    } = &listing.source
    else {
        return 0;
    };
    if *min_grade > 0
        || crate::projection::lapsed(listing.expires.at, listing.expires.clock, w.now())
    {
        return 0;
    }
    let Ok(bidder) = trading_buyer(w, listing) else {
        return 0;
    };
    let units = funded_units(w, listing, &bidder).min(listing.quantity);
    if matches!(bidder, BidBuyer::House(_)) {
        return units;
    }
    if personal_bid_receives(w, listing, *vault).is_err() {
        return 0;
    }
    match personal_bid_room(w, *vault, &commodity.0, units, &mut |_| Ok(0)) {
        Ok(()) => units,
        Err(CapacityRefusal::Refused { fits, .. }) => fits.min(units),
        Err(CapacityRefusal::Unreadable) => 0,
    }
}

/// What a personal bid's escrow still holds, in minor units, or `None` when the hold is
/// gone (doc 48 cut EX.1a).
fn escrow_of(w: &World, listing: &Listing) -> Option<i64> {
    let escrow = listing.escrow?;
    w.module_state::<EconomyStore>()?
        .snapshot()
        .hold(escrow)
        .filter(|h| h.status.is_held())
        .map(|h| h.amount.minor())
}

/// **Room for a personal bid's goods** (doc 48 cut EX.1a; Q-48-49): bulk goods are poured
/// into a governed hold only from its port's own counters ([`crate::seller::BID_INTO_HOLD`];
/// `post_bid` refuses the same, this is the belt), and the capacity pre-check a purchase
/// into an endpoint makes ([`lot_precheck`]'s), before any money moves. `read_pool` says what
/// lies there.
fn personal_bid_room(
    w: &World,
    vault: mush_economy::VaultId,
    commodity: &mush_core::CanonicalId,
    quantity: u64,
    read_pool: &mut dyn FnMut(&mush_core::CanonicalId) -> Result<u64, CapacityReadError>,
) -> Result<(), CapacityRefusal> {
    let destination = mush_inventory::EndpointRef(vault);
    if let Some(gate) = crate::module::venue_gate(w)
        && gate.governed(w, destination)
        && !crate::module::sells_as_lots(w, commodity)
    {
        return Err(CapacityRefusal::Refused {
            fits: 0,
            line: crate::seller::BID_INTO_HOLD.to_owned(),
        });
    }
    if let Some(capacity) = crate::module::capacity_provider(w)
        && let Some(plan) = capacity.plan(w, destination)
    {
        if !plan.within_bounds() {
            return Err(CapacityRefusal::Unreadable);
        }
        capacity.check(&plan, commodity, quantity, read_pool)?;
    }
    Ok(())
}

/// [`personal_bid_room`] with what lies there now, for a seller.
fn personal_bid_fits(
    ctx: &impl Reads,
    vault: mush_economy::VaultId,
    commodity: &mush_core::CanonicalId,
    quantity: u64,
) -> Result<(), CapacityRefusal> {
    let mut read_pool = |c: &mush_core::CanonicalId| {
        crate::lot::held_balance(ctx, mush_inventory::EndpointRef(vault), c)
            .map_err(|()| CapacityReadError)
    };
    personal_bid_room(ctx.world(), vault, commodity, quantity, &mut read_pool)
}

/// A sale's refusal for want of room.
fn no_room(refusal: CapacityRefusal) -> MarketError {
    match refusal {
        CapacityRefusal::Refused { line, .. } => MarketError::bad(line),
        CapacityRefusal::Unreadable => MarketError::bad(CAPACITY_UNREADABLE),
    }
}

/// A vendor account's available balance — posted minus held, the list row's own
/// arithmetic — or `None` when it cannot be read.
fn available_of(w: &World, account: mush_economy::AccountId) -> Option<i64> {
    w.module_state::<EconomyStore>()?
        .snapshot()
        .account(account)
        .map(|a| {
            a.posted_balance
                .minor()
                .saturating_sub(a.held_amount.minor())
        })
}

/// The sale contract's name: `market sale #{quote} to bid #{listing}`, with the policy's
/// memo appended as ` ({memo})` when it fits [`mush_economy::MAX_CONTRACT_NAME_BYTES`]
/// (dropped when it does not), and `market sale #{quote}` if even that is over.
fn sale_name(quote: QuoteId, listing: ListingId, memo: Option<&SmolStr>) -> SmolStr {
    let base = format!("market sale #{} to bid #{}", quote.0, listing.0);
    if let Some(memo) = memo {
        let with = format!("{base} ({memo})");
        if with.len() <= mush_economy::MAX_CONTRACT_NAME_BYTES {
            return SmolStr::new(with);
        }
    }
    if base.len() <= mush_economy::MAX_CONTRACT_NAME_BYTES {
        SmolStr::new(base)
    } else {
        SmolStr::new(format!("market sale #{}", quote.0))
    }
}

/// **What the seller holds for sale at `source`** (cut IC10's step 11, factored by doc
/// 20 cut SM.5 so the sale and its preview read it one way): the source pool of
/// `commodity` less every sale from it still in flight (`delivery_pending`).
///
/// # Errors
///
/// [`SOURCE_UNREADABLE`] when the pool cannot be read — refused, never read as zero.
fn held_for_sale(
    ctx: &impl Reads,
    actor: ObjId,
    source: mush_inventory::EndpointRef,
    commodity: &mush_core::CanonicalId,
    takes: &dyn Fn(u8) -> bool,
) -> Result<u64, MarketError> {
    // Doc 39 cut IN.11: an indivisible good is held as its free lots, never as a pool; doc 48
    // unit PL.8: those the bidding house takes.
    if crate::module::sells_as_lots(ctx.world(), commodity) {
        let lots = sale_lots(ctx, actor, source, commodity, takes)?;
        return Ok(u64::try_from(lots.len()).unwrap_or(0));
    }
    let Ok(pool) = crate::lot::pool_available(ctx, source, commodity) else {
        return Err(MarketError::bad(SOURCE_UNREADABLE));
    };
    Ok(pool.saturating_sub(being_handed_over(ctx, actor, source, commodity)))
}

/// **How much of `commodity` at `source` `seller` has sold into bids and not handed over yet.** It
/// still lies there, and is nobody's to sell again.
#[must_use]
pub fn being_handed_over(
    ctx: &impl Reads,
    seller: ObjId,
    source: mush_inventory::EndpointRef,
    commodity: &mush_core::CanonicalId,
) -> u64 {
    let seller = PrincipalId::Object(seller);
    ctx.world()
        .module_state::<MarketStore>()
        .into_iter()
        .flat_map(|s| s.quotes_of_seller(&seller))
        .filter(|q| {
            q.lot
                .as_ref()
                .is_some_and(|l| l.source.0 == source && l.commodity.0 == *commodity)
        })
        .filter(|q| delivery_pending(ctx, q))
        .fold(0_u64, |sum, q| sum.saturating_add(q.quantity))
}

/// **What `seller` sold into bids out of `source`**, the newest `max` in id order, each with what its contract
/// pays them. A sale that was given back is not among them.
#[must_use]
pub fn sales_out_of(
    w: &World,
    seller: ObjId,
    source: mush_inventory::EndpointRef,
    max: usize,
) -> Vec<(QuoteId, Amount)> {
    let seller = PrincipalId::Object(seller);
    let (Some(market), Some(economy)) = (
        w.module_state::<MarketStore>(),
        w.module_state::<EconomyStore>(),
    ) else {
        return Vec::new();
    };
    let book = economy.snapshot();
    let is_theirs =
        |id: mush_economy::AccountId| book.account(id).is_some_and(|it| it.owner == seller);
    let mut sales: Vec<_> = market
        .quotes_of_seller(&seller)
        .filter(|q| q.settled.is_some() || awaits_goods(w, q))
        .filter(|q| {
            let lot = q.lot.as_ref();
            lot.is_some_and(|l| l.kind == PaidKind::Deliver && l.source.0 == source)
        })
        .filter_map(|q| {
            let terms = &book.contract(q.contract?)?.consent.terms;
            let paid = terms.outcomes.iter().flat_map(|outcome| &outcome.payouts);
            let net = paid.filter_map(|payout| match payout.share {
                Share::Exact(amount) if is_theirs(payout.to) => Some(amount.minor()),
                _ => None,
            });
            Some((q.id, Amount::from_minor(net.fold(0, i64::saturating_add))))
        })
        .collect();
    sales.sort_unstable_by_key(|(id, _)| *id);
    sales.drain(..sales.len().saturating_sub(max));
    sales
}

/// **Whether a refused sale into a bid can be made a little later**, with nothing to do for the seller
/// but wait: they have as many sales open as are taken at once, and those settle by themselves.
#[must_use]
pub fn sale_waits(refusal: &MarketError) -> bool {
    matches!(refusal, MarketError::Bad(why) if why == SALES_STANDING || why == SALES_SETTLING)
}

/// Why the contract of a sale is refused: [`SALES_SETTLING`] at a cap that the seller's own sales will make
/// room under. The cap counts contracts of every kind, and of those only a sale ends by itself.
fn sale_refused(
    w: &World,
    seller: &PrincipalId,
    refusal: mush_economy::ContractError,
) -> MarketError {
    let settles = || {
        w.module_state::<MarketStore>()
            .into_iter()
            .flat_map(|s| s.quotes_of_seller(seller))
            .any(|q| awaits_goods(w, q))
    };
    if matches!(refusal, mush_economy::ContractError::TooLarge(_)) && settles() {
        return MarketError::bad(SALES_SETTLING);
    }
    MarketError::Contract(refusal)
}

/// Whether `q` is a sale into a bid that is in force and not settled.
fn awaits_goods(w: &World, q: &Quote) -> bool {
    q.activated
        && q.settled.is_none()
        && q.lot.as_ref().is_some_and(|l| l.kind == PaidKind::Deliver)
        && q.contract.is_some_and(|c| {
            w.module_state::<EconomyStore>()
                .and_then(|s| s.snapshot().contract(c))
                .is_some_and(|k| !k.state.is_terminal())
        })
}

/// **What the seller holds for a bid, the house's rule applied** (doc 48 unit PL.8): step 11's
/// holding, and [`NOT_AS_HELD`] for a seller who holds lots of the good there but none the house
/// takes, so the refusal says why rather than that nothing is held.
fn held_as_taken(
    ctx: &impl Reads,
    actor: ObjId,
    source: mush_inventory::EndpointRef,
    commodity: &mush_core::CanonicalId,
    takes: &dyn Fn(u8) -> bool,
) -> Result<u64, MarketError> {
    let held = held_for_sale(ctx, actor, source, commodity, takes)?;
    if held == 0 && held_for_sale(ctx, actor, source, commodity, &|_| true)? > 0 {
        return Err(MarketError::bad(NOT_AS_HELD));
    }
    Ok(held)
}

/// **The house's rule on a lot's grade** (doc 48 unit PL.8): a port institution's bid asks the
/// gate ([`crate::module::VenueGate::house_takes`]); any other bid takes every grade.
fn house_rule<'g>(
    w: &World,
    gate: Option<&'g std::sync::Arc<dyn crate::module::VenueGate>>,
    listing: &Listing,
    commodity: &'g mush_core::CanonicalId,
) -> impl Fn(u8) -> bool {
    let house = gate.filter(|g| g.port_seller(w, &listing.market, &listing.seller));
    move |grade| house.is_none_or(|g| g.house_takes(commodity, grade))
}

/// **A sale of an indivisible good names one lot** (doc 39 cut IN.11).
pub const ONE_LOT_A_SALE: &str = "A part sells one at a time: sell 1.";

/// The most units that one sale of `commodity` can name ([`ONE_LOT_A_SALE`]).
fn most_a_sale(w: &World, commodity: &mush_core::CanonicalId) -> u64 {
    if crate::module::sells_as_lots(w, commodity) {
        1
    } else {
        u64::MAX
    }
}

/// **The lots of an indivisible `commodity` at `source` free to sell** (doc 39 cut IN.11): held
/// by no lot hold (a listing, an order) and named by none of the seller's sales still in
/// flight, in lot order. Doc 48 unit PL.8: of a grade the buyer `takes`.
fn sale_lots(
    ctx: &impl Reads,
    actor: ObjId,
    source: mush_inventory::EndpointRef,
    commodity: &mush_core::CanonicalId,
    takes: &dyn Fn(u8) -> bool,
) -> Result<Vec<mush_inventory::LotId>, MarketError> {
    let Some(families) = crate::module::lot_supply(ctx.world()) else {
        return Err(MarketError::bad(SOURCE_UNREADABLE));
    };
    let seller = PrincipalId::Object(actor);
    let flying: std::collections::BTreeSet<mush_inventory::LotId> = ctx
        .world()
        .module_state::<MarketStore>()
        .map(|s| {
            s.quotes_of_seller(&seller)
                .filter(|q| delivery_pending(ctx, q))
                .filter_map(|q| q.lot.as_ref().and_then(|l| l.lot))
                .collect()
        })
        .unwrap_or_default();
    // A lot family the market cannot read is refused, never read as no lots.
    let lots = mush_inventory::lots_at(ctx, &families, source)
        .map_err(|error| MarketError::bad(format!("{SOURCE_UNREADABLE} ({error})")))?;
    Ok(lots
        .into_iter()
        .filter(|lot| {
            lot.commodity() == commodity
                && takes(lot.grade().get())
                && !flying.contains(&lot.id())
                // A hold the market's context cannot read is not read as one (the stock
                // clerk's rule); the Deliver prepare refuses a held lot inside its transaction.
                && ctx
                    .record(&families.lot_holds, &lot.id())
                    .ok()
                    .flatten()
                    .is_none()
        })
        .map(mush_inventory::Lot::id)
        .collect())
}

/// **Steps 7 and 8 of [`sell_into_bid`]**: the endpoint the goods leave from, named or else the
/// gate's placement. The seller may take from it, it is not the bid's own vault, and the port's rules
/// admit it.
///
/// The actor is the one who is paid, so the goods must be theirs ([`crate::seller::owns_goods_at`]).
/// A hull's hold is left out: the gate has said who trades it, and a hauling house's helm sells
/// its house's cargo through a purse of its own.
fn sale_source(
    w: &World,
    actor: ObjId,
    gate: Option<&std::sync::Arc<dyn crate::module::VenueGate>>,
    listing: &Listing,
    named: Option<mush_inventory::EndpointRef>,
    presence: crate::module::Presence,
) -> Result<mush_inventory::EndpointRef, MarketError> {
    let placed = || gate.and_then(|g| g.endpoint_for(w, actor, &listing.market, presence));
    let Some(source) = named.or_else(placed) else {
        return Err(MarketError::bad(NAME_SOURCE));
    };
    let bids_own =
        matches!(&listing.source, Supply::Wanted { vault, .. } if *vault == source.vault());
    if !mush_inventory::may_take(w, actor, source) || bids_own {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    }
    // 8. The presence gate in its own words (NOT_IN_PORT, HOLD_UNDER_WAY,
    // HOLD_ELSEWHERE — the cross-port sale — and NOT_YOUR_CHARTER), then the port's
    // hold-only rule.
    let mut hold = false;
    if let Some(gate) = gate {
        gate.admit(w, actor, &listing.market, Some(source), presence)
            .map_err(|r| MarketError::bad(r.line))?;
        hold = gate.governed(w, source);
        if !hold && gate.port_seller(w, &listing.market, &listing.seller) {
            return Err(MarketError::bad(HOLD_ONLY_SOURCE));
        }
    }
    if !hold && !crate::seller::owns_goods_at(w, &PrincipalId::Object(actor), source) {
        return Err(MarketError::bad(NOT_SELLERS_GOODS));
    }
    Ok(source)
}

/// **The bid at `market` that pays `actor` most for `commodity` out of `source` now**, and how many
/// units it still buys in one sale ([`bid_units`]; one of a part). Only a bid that a sale is not refused
/// into counts: one that they may see, that is not their own, that the law of the port leaves them, from
/// a place that the port lets them sell from, and that takes something of what lies there free to sell.
/// The oldest of equal ones.
#[must_use]
pub fn best_bid<'w>(
    ctx: &'w impl Reads,
    actor: ObjId,
    market: &crate::MarketId,
    source: mush_inventory::EndpointRef,
    commodity: &mush_core::CanonicalId,
) -> Option<(&'w Listing, u64)> {
    let w = ctx.world();
    let gate = crate::module::venue_gate(w);
    let here = crate::module::Presence::Here;
    let trader = PrincipalId::Object(actor);
    w.module_state::<MarketStore>()?
        .live_listings()
        .filter(|l| {
            l.market == *market
                && matches!(&l.source, Supply::Wanted { commodity: good, .. } if good.0 == *commodity)
                && may_view_listing(w, actor, l)
                && bid_buyer(w, actor, l).is_ok()
                && crate::module::law_of_trade(w, &trader, market, commodity, l.private_to.is_some())
                    .is_ok()
                && sale_source(w, actor, gate.as_ref(), l, Some(source), here).is_ok()
        })
        .filter(|l| {
            let takes = house_rule(w, gate.as_ref(), l, commodity);
            held_for_sale(ctx, actor, source, commodity, &takes).is_ok_and(|held| held > 0)
        })
        .map(|l| (l, bid_units(w, l).min(most_a_sale(w, commodity))))
        .filter(|(_, units)| *units > 0)
        .max_by_key(|(l, _)| (crate::fees::bid_net_unit(w, l), l.price, std::cmp::Reverse(l.id)))
}

/// What a sale into a standing bid could take now (doc 20 cut SM.5, §7.2): read-only.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BidTake {
    /// The bid listing.
    pub listing: ListingId,
    /// The good's name as the listing line prints it.
    pub name: String,
    /// The house's name (the vendor's shop name).
    pub house: String,
    /// The bid's price per unit.
    pub price: Amount,
    /// The bid's unfilled intake (its listing quantity).
    pub remaining: u64,
    /// What the seller holds for sale at the source (pool less in-flight sales).
    pub held: u64,
    /// What the seller has sold from there already and not handed over yet ([`being_handed_over`]).
    pub handing_over: u64,
    /// How many whole units the house can fund at the price.
    pub house_units: u64,
    /// How many units one sale can hand over: one of a part ([`ONE_LOT_A_SALE`]), and what a
    /// person's store has room for when they do not all fit; else no bound.
    pub room: u64,
    /// The source the sale would default to (or the one named).
    pub source: mush_inventory::EndpointRef,
}

impl BidTake {
    /// What `=all` sells: `min(remaining, held, house_units, room)`.
    #[must_use]
    pub fn take(&self) -> u64 {
        self.remaining
            .min(self.held)
            .min(self.house_units)
            .min(self.room)
    }

    /// Why nothing is held there although the goods still lie there, when they are sold already.
    #[must_use]
    pub fn handed_over_line(&self) -> Option<String> {
        handed_over_line(self.held, self.handing_over)
    }
}

/// [`SELL_HANDED_OVER`], when nothing is free of a good because it is sold and on its way out.
fn handed_over_line(held: u64, handing_over: u64) -> Option<String> {
    (held == 0 && handing_over > 0)
        .then(|| SELL_HANDED_OVER.replace("{qty}", &handing_over.to_string()))
}

/// **What a sale into a standing bid could take now** (doc 20 cut SM.5, §7.2; lead
/// ruling 8): exactly [`sell_into_bid`]'s read-only steps 1 (the listing, viewable,
/// a bid), 2 (the house trades), 3 (the deadline), 5 (the grade floor), 7 (the
/// source, named or the gate's placement, held by the seller), 8 (the presence gate
/// and the hold-only rule) and 11 (the pool less every in-flight sale), with the same
/// refusals — so a preview never says more than a sale would — and the house's
/// fundable units from its available funds over the price. A person's bid takes what
/// their store has room for, and is refused as the sale would be when none fits. Writes nothing.
///
/// # Errors
///
/// [`MarketError`], exactly as [`sell_into_bid`] refuses at those steps.
pub fn bid_take(
    ctx: &impl Reads,
    actor: ObjId,
    listing: ListingId,
    source: Option<mush_inventory::EndpointRef>,
    presence: crate::module::Presence,
) -> Result<BidTake, MarketError> {
    // 1.
    let Some(listing) = ctx
        .world()
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(listing).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    if !may_view_listing(ctx.world(), actor, &listing) {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    }
    let Supply::Wanted {
        vault,
        commodity,
        min_grade,
    } = listing.source.clone()
    else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    let commodity = commodity.0;
    // 2.
    let bidder = bid_buyer(ctx.world(), actor, &listing)?;
    // 3.
    if crate::projection::lapsed(listing.expires.at, listing.expires.clock, ctx.world().now()) {
        return Err(MarketError::bad(BID_LAPSED));
    }
    // 5.
    if min_grade > 0 {
        return Err(MarketError::bad(GRADED_BID));
    }
    // 7 and 8.
    let gate = crate::module::venue_gate(ctx.world());
    let source = sale_source(
        ctx.world(),
        actor,
        gate.as_ref(),
        &listing,
        source,
        presence,
    )?;
    // 11. Doc 48 unit PL.8: the lots a port house's bid takes.
    let takes = house_rule(ctx.world(), gate.as_ref(), &listing, &commodity);
    let held = held_as_taken(ctx, actor, source, &commodity, &takes)?;
    if matches!(bidder, BidBuyer::Personal) {
        personal_bid_receives(ctx.world(), &listing, vault)?;
    }
    // Step 10's funds, read as a count.
    let house_units = funded_units(ctx.world(), &listing, &bidder);
    // The listing line's own name: the catalogue entry's, else its code.
    let name = ctx
        .world()
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&listing.catalog).map(|e| e.name.to_string()))
        .unwrap_or_else(|| listing.catalog.code.to_string());
    let mut take = BidTake {
        listing: listing.id,
        name,
        house: crate::seller::seller_name(ctx.world(), &listing),
        price: listing.price,
        remaining: listing.quantity,
        held,
        handing_over: being_handed_over(ctx, actor, source, &commodity),
        house_units,
        room: most_a_sale(ctx.world(), &commodity),
        source,
    };
    if matches!(bidder, BidBuyer::Personal) {
        match personal_bid_fits(ctx, vault, &commodity, take.take()) {
            Ok(()) => {}
            Err(CapacityRefusal::Refused { fits, .. }) if fits > 0 => take.room = fits,
            Err(refusal) => return Err(no_room(refusal)),
        }
    }
    Ok(take)
}

/// A bid that a sale is asked into ([`asked_bid`]).
struct AskedBid {
    listing: Listing,
    /// Where the goods go.
    vault: mush_economy::VaultId,
    commodity: mush_core::CanonicalId,
    bidder: BidBuyer,
}

/// **Steps 1 to 5 of [`sell_into_bid`]**: the bid, its buyer, its deadline, the quantity and the
/// grade.
fn asked_bid(
    ctx: &impl Reads,
    actor: ObjId,
    req: &BidSaleRequest,
) -> Result<AskedBid, MarketError> {
    // 1. The listing, viewable, and a bid — one answer for absent and unviewable.
    let Some(listing) = ctx
        .world()
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(req.listing).cloned())
    else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    if !may_view_listing(ctx.world(), actor, &listing) {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    }
    let Supply::Wanted {
        vault,
        commodity,
        min_grade,
    } = listing.source.clone()
    else {
        return Err(MarketError::NoStanding(NO_SUCH_LISTING));
    };
    let commodity = commodity.0;
    // 2. The house trades (doc 48 cut EX.1a: or the personal bidder may, and the seller
    // may sell into it: not their own bid, and the one seller a private bid names).
    let bidder = bid_buyer(ctx.world(), actor, &listing)?;
    // 3. The deadline.
    if crate::projection::lapsed(listing.expires.at, listing.expires.clock, ctx.world().now()) {
        return Err(MarketError::bad(BID_LAPSED));
    }
    // 4. The quantity, against the intake still wanted.
    let quantity = req.quantity;
    if quantity == 0 || quantity > crate::record::MAX_QUANTITY {
        return Err(MarketError::bad("That is not a quantity this market buys."));
    }
    if listing.quantity == 0 {
        return Err(MarketError::bad(NOT_BUYING));
    }
    if quantity > listing.quantity {
        return Err(MarketError::bad(
            OVER_INTAKE.replace("{remaining}", &listing.quantity.to_string()),
        ));
    }
    // 5. Pool stock carries no grade (tacsim posts 0).
    if min_grade > 0 {
        return Err(MarketError::bad(GRADED_BID));
    }
    Ok(AskedBid {
        listing,
        vault,
        commodity,
        bidder,
    })
}

/// What a sale into a bid settles on, before anything is written ([`agreed_sale`]).
struct AgreedSale {
    source: mush_inventory::EndpointRef,
    /// The lot itself, of an indivisible good.
    sold_lot: Option<mush_inventory::LotId>,
    gross: Amount,
    /// The buyer's account.
    payer: mush_economy::AccountId,
    instrument: InstrumentId,
    proceeds: crate::module::Proceeds,
    payouts: Vec<PayoutShare>,
    /// The venue's cut and levy.
    fee_total: i64,
    /// What the seller gets.
    net: Amount,
}

/// **Steps 7 to 14 of [`sell_into_bid`]**: the seller's goods, the port's rules, the seller's account,
/// the split and the buyer's money.
#[allow(clippy::too_many_lines)] // the checks of one act, in their order
fn agreed_sale(
    ctx: &impl Reads,
    actor: ObjId,
    req: &BidSaleRequest,
    bid: &AskedBid,
) -> Result<AgreedSale, MarketError> {
    let AskedBid {
        listing,
        vault,
        commodity,
        bidder,
    } = bid;
    let (vault, quantity) = (*vault, req.quantity);
    // 7 and 8. Where the goods leave from.
    let gate = crate::module::venue_gate(ctx.world());
    let source = sale_source(
        ctx.world(),
        actor,
        gate.as_ref(),
        listing,
        req.source,
        req.presence,
    )?;
    // 8b. Doc 50 unit LW.1 (Q-50-34): the law of the venue for the good, asked of the seller
    // into a public bid.
    crate::module::law_of_trade(
        ctx.world(),
        &PrincipalId::Object(actor),
        &listing.market,
        commodity,
        listing.private_to.is_some(),
    )?;
    // 9. Somebody answers the fact the contract is gated on.
    if !mush_economy::has_fact_provider(ctx.world(), mush_inventory::NS) {
        return Err(MarketError::bad(UNSETTLEABLE));
    }
    // 10. The house can fund the whole sale. Doc 48 cut EX.1a: a personal bid pays out of
    // its own escrow, which must still cover it.
    let gross = i64::try_from(quantity)
        .ok()
        .and_then(|q| listing.price.minor().checked_mul(q))
        .map(Amount::from_minor)
        .ok_or_else(|| MarketError::bad(UNSETTLEABLE))?;
    match bidder {
        BidBuyer::House(vendor) => {
            if available_of(ctx.world(), vendor.account)
                .is_none_or(|available| available < gross.minor())
            {
                return Err(MarketError::bad(UNFUNDED));
            }
        }
        BidBuyer::Personal => {
            if !crate::seller::bid_funds(ctx.world(), listing, quantity)
                || !crate::seller::bidder_holds_vault(ctx.world(), &listing.seller, vault)
            {
                return Err(MarketError::bad(crate::seller::BIDDER_NOT_BUYING));
            }
            // Doc 48e (exchange G11; 48d H-01): the bid's destination takes delivery here and
            // now (a hold whose hull has sailed, or berths at another port, takes nothing).
            if let Some(gate) = gate.as_ref() {
                gate.receives_at(
                    ctx.world(),
                    &listing.market,
                    mush_inventory::EndpointRef(vault),
                )
                .map_err(|r| MarketError::bad(r.line))?;
            }
            personal_bid_fits(ctx, vault, commodity, quantity).map_err(no_room)?;
        }
    }
    // 11. Over-selling: the pool, less every sale from it still in flight. Doc 48 unit PL.8: the
    // lots a port house's bid takes.
    let takes = house_rule(ctx.world(), gate.as_ref(), listing, commodity);
    let held = held_as_taken(ctx, actor, source, commodity, &takes)?;
    let seller = PrincipalId::Object(actor);
    if held < quantity {
        let handing_over = being_handed_over(ctx, actor, source, commodity);
        return Err(MarketError::bad(
            handed_over_line(held, handing_over).unwrap_or_else(|| {
                SELL_SHORT
                    .replace("{held}", &held.to_string())
                    .replace("{qty}", &quantity.to_string())
            }),
        ));
    }
    // Doc 39 cut IN.11: an indivisible good sells one lot a sale, the lot itself handed over.
    let sold_lot = if crate::module::sells_as_lots(ctx.world(), commodity) {
        if quantity != 1 {
            return Err(MarketError::bad(ONE_LOT_A_SALE));
        }
        Some(
            sale_lots(ctx, actor, source, commodity, &takes)?
                .first()
                .copied()
                .ok_or_else(|| MarketError::bad(SOURCE_UNREADABLE))?,
        )
    } else {
        None
    };
    // 12. The seller's account, in the house's instrument.
    let Some(payer) = ctx
        .world()
        .module_state::<MarketStore>()
        .and_then(|s| crate::seller::seller_account(s, listing))
    else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(instrument) = crate::api::account_instrument(ctx, payer) else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(seller_account) = principal_account(ctx, &instrument, &seller) else {
        return Err(MarketError::bad(
            "You need an account before a vendor can pay you.",
        ));
    };
    // 13. Standing sales against this house, and the store's own caps.
    let standing = ctx
        .world()
        .module_state::<MarketStore>()
        .into_iter()
        .flat_map(|s| s.quotes_of_seller(&seller))
        .filter(|q| q.buyer == listing.seller && awaits_goods(ctx.world(), q))
        .count();
    if standing >= MAX_OPEN_SALES_PER_BUYER {
        return Err(MarketError::bad(SALES_STANDING));
    }
    if ctx
        .world()
        .module_state::<MarketStore>()
        .is_none_or(|s| s.quotes.len() >= MAX_QUOTES)
    {
        return Err(MarketError::bad("The market is busy; try later."));
    }
    // 14. The proceeds policy, its split validated (unwired: no cuts, basis 0).
    let proceeds = match crate::module::proceeds_policy(ctx.world()) {
        None => crate::module::Proceeds::default(),
        Some(policy) => {
            let terms = crate::module::SaleTerms {
                seller: &seller,
                source,
                house: &listing.seller,
                market: &listing.market,
                listing: listing.id,
                commodity,
                quantity,
                price: listing.price,
                gross,
            };
            let p = policy
                .proceeds(ctx.world(), &terms)
                .map_err(|r| MarketError::bad(r.line))?;
            if !proceeds_valid(ctx, &p, &instrument, gross) {
                tracing::error!(
                    listing = listing.id.0,
                    "market: a proceeds policy returned a split the market cannot settle"
                );
                return Err(MarketError::bad(UNSETTLEABLE));
            }
            p
        }
    };
    // Doc 48e (exchange G4; Q-48-8): a sale into a person's bid pays the venue's cut and levy,
    // as a sale off a person's ask does; a house's bid pays neither.
    let fee_rows = match bidder {
        BidBuyer::Personal => crate::fees::bid_fee_rows(ctx.world(), listing, gross),
        BidBuyer::House(_) => Vec::new(),
    };
    let Some(payouts) =
        crate::fees::bid_sale_payouts(seller_account, gross, &fee_rows, &proceeds.cuts)
    else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(fee_total) = fee_rows
        .iter()
        .try_fold(0_i64, |sum, (_, a)| sum.checked_add(a.minor()))
    else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(cut_total) = proceeds
        .cuts
        .iter()
        .try_fold(fee_total, |sum, c| sum.checked_add(c.amount.minor()))
    else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(net_minor) = gross.minor().checked_sub(cut_total).filter(|n| *n >= 0) else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let net = Amount::from_minor(net_minor);
    // The buyer is told of a contract as soon as it is offered, so whether their escrow would be
    // placed is asked before that.
    let (against, cannot_pay) = match bidder {
        BidBuyer::House(_) => (None, HOUSE_CANNOT_PAY),
        BidBuyer::Personal => (listing.escrow, crate::seller::BIDDER_NOT_BUYING),
    };
    match mush_economy::may_place_escrow(ctx.world(), &listing.seller, payer, gross, against) {
        // An undecided key says nothing of the money: the sale itself asks the store for it
        // (`key_decided`).
        Ok(true)
        | Err(mush_economy::ContractError::Refused(mush_economy::EconomyError::RetryShortly)) => {}
        Ok(false) | Err(_) => return Err(MarketError::bad(cannot_pay)),
    }
    Ok(AgreedSale {
        source,
        sold_lot,
        gross,
        payer,
        instrument,
        proceeds,
        payouts,
        fee_total,
        net,
    })
}

/// **What `+market/sell <listing>=all` sells** (doc 20 cut SM.5): what the bid takes now, read through
/// the same steps as the preview. Nothing to take is refused with the reason.
///
/// # Errors
///
/// [`MarketError`], as [`bid_take`]'s, and when the bid takes nothing.
pub(crate) fn all_it_takes(
    ctx: &impl Reads,
    actor: ObjId,
    listing: ListingId,
    source: Option<mush_inventory::EndpointRef>,
    presence: crate::module::Presence,
) -> Result<u64, MarketError> {
    let take = bid_take(ctx, actor, listing, source, presence)?;
    let units = take.take();
    if units == 0 {
        return Err(MarketError::bad(match take.handed_over_line() {
            _ if take.remaining == 0 => NOT_BUYING.to_owned(),
            _ if take.house_units == 0 => UNFUNDED.to_owned(),
            Some(line) => line,
            None => SELL_NONE_HELD.to_owned(),
        }));
    }
    Ok(units)
}

/// **Whether `+market/sell <listing>=all` is taken from `actor` now**, and how many units it sells: the
/// command's own checks, and the room for one more contract. It cannot know of an act of theirs that has
/// not landed.
///
/// # Errors
///
/// [`MarketError`], as the command refuses.
pub fn may_sell_all(
    ctx: &impl Reads,
    actor: ObjId,
    listing: ListingId,
    presence: crate::module::Presence,
) -> Result<u64, MarketError> {
    let quantity = all_it_takes(ctx, actor, listing, None, presence)?;
    let req = BidSaleRequest {
        listing,
        quantity,
        source: None,
        presence,
    };
    let bid = asked_bid(ctx, actor, &req)?;
    agreed_sale(ctx, actor, &req, &bid)?;
    let seller = PrincipalId::Object(actor);
    mush_economy::may_offer_contract(ctx.world(), &seller, &bid.listing.seller)
        .map_err(|e| sale_refused(ctx.world(), &seller, e))?;
    Ok(quantity)
}

/// **The one sale-into-a-bid path** (doc 18 §4.3 "Bids that take real lots", D-18-26;
/// cut IC10): the typed `+market/sell <listing>=<qty>` with `Presence::Here`, and IC11's
/// executor with `Presence::Ship(hull)` and `source: None` (lead ruling (c)).
///
/// **Every refusal returns before `offer_contract`** (lead ruling (d)): the listing and
/// its bid shape, the house, the deadline, the quantity against the remaining intake,
/// the grade floor, a queued submission, the source and its custody, the presence gate
/// and the port's hold-only rule, the composed `inventory` fact namespace, the house's
/// funds, the source pool less every in-flight sale from it (`delivery_pending`), the
/// seller's account, the standing-sales and store caps, and the proceeds policy with its
/// split validated. Then, in `accept_at`'s order: the quote id, the window and cutoff,
/// the marker id derived from the contract the offer is about to mint
/// (`EconomyStore::peek_next_contract`, verified after the offer), the offer, the quote
/// written before either acceptance (R9a), the seller's in-verb acceptance (doc 18
/// §4.3's "no seller accept" is no step **asked** of the seller), the house's
/// programmatic acceptance (its escrow and the activation), the one deliver leg staged
/// through `paid_leg`, the bid's intake committed, and the quote activated. **Money
/// never moves before the matter**: the contract is gated on
/// `Fact{inventory, inventory.transferred, <marker>}`.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
#[allow(clippy::too_many_lines)]
pub fn sell_into_bid(ctx: &mut Ctx<'_>, req: &BidSaleRequest) -> Result<BidSale, MarketError> {
    let actor = ctx.actor;
    let bid = asked_bid(ctx, actor, req)?;
    // 6. IC8's seam: a queued submission this step means the leg could not be staged.
    if ctx.authoritative_pending(actor) {
        return Err(MarketError::bad(SELL_BUSY));
    }
    // 6b. Doc 18 cut IC14 row 2: a full engine queue would drop the deliver leg
    // AFTER the house's escrow, so refuse before any contract. The seam counts the
    // queued actors and every submission deferred earlier in this outbox (the
    // executor sells as several pilots in one `fire_due`).
    if ctx.authoritative_queue_full() {
        return Err(MarketError::bad(SELL_QUEUE_FULL));
    }
    let AgreedSale {
        source,
        sold_lot,
        gross,
        payer,
        instrument,
        proceeds,
        payouts,
        fee_total,
        net,
    } = agreed_sale(ctx, actor, req, &bid)?;
    key_decided(ctx)?;
    let AskedBid {
        listing,
        vault,
        commodity,
        bidder,
    } = bid;
    let (quantity, seller) = (req.quantity, PrincipalId::Object(actor));
    let house = listing.seller.clone();
    // 15. The quote id, the window and cutoff, and the marker id.
    let Some(quote) = ctx
        .w
        .module_state_mut::<MarketStore>()
        .and_then(MarketStore::alloc_quote)
    else {
        return Err(MarketError::bad("The market is busy; try later."));
    };
    persist_meta(ctx);
    let accepted_at = ctx.w.now();
    let (Some(cutoff), Some(deadline)) = (
        accepted_at
            .checked_add(DRAW_WINDOW_SECS)
            .and_then(|t| t.checked_sub(DRAW_SETTLE_MARGIN_SECS)),
        accepted_at.checked_add(DRAW_WINDOW_SECS),
    ) else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Some(peeked) = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::peek_next_contract)
    else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    let Ok(marker) = mush_inventory::derived_marker_id(
        ctx.w.world_ic_now().at,
        &serde_json::json!({
            "kind": "market.deliver",
            "contract": peeked,
            "listing": listing.id.0,
            "quantity": quantity,
        }),
    ) else {
        return Err(MarketError::bad(UNSETTLEABLE));
    };
    // 16. The offer.
    let spec = sale_spec(
        &SaleShape {
            quote,
            listing: &listing,
            buyer: &house,
            buyer_account: payer,
            seller: actor,
            gross,
            payouts,
            deadline,
            marker: &marker,
        },
        proceeds.memo.as_ref(),
    );
    // 17. The quote, built before the offer (R9a writes it before either acceptance).
    let paid = PaidLot {
        kind: PaidKind::Deliver,
        source: LotEndpoint(source),
        destination: LotEndpoint(mush_inventory::EndpointRef(vault)),
        commodity: LotCommodity(commodity.clone()),
        grade: 0,
        accepted_at,
        draw_by: Some(cutoff),
        marker: Some(marker.clone()),
        lot: sold_lot,
    };
    let mut q = Quote {
        id: quote,
        listing: listing.id,
        buyer: house.clone(),
        seller: seller.clone(),
        catalog: listing.catalog.clone(),
        market: listing.market.clone(),
        visibility: listing.visibility,
        source: None,
        price: listing.price,
        quantity,
        booked_loss: Amount::ZERO,
        activated: false,
        self_dealt: mush_economy::acts_for(ctx.w, actor, &house),
        definition_version: listing.definition_version,
        observed: ObservedRevisions {
            definition_version: listing.definition_version,
            listing: listing.revision,
            artefact: None,
            source: None,
            state: None,
        },
        expires: EconomicDeadline {
            clock: EconomicClock::RealUtc,
            at: deadline,
        },
        availability: None,
        contract: Some(ContractId(peeked)),
        settled: None,
        lot: Some(paid.clone()),
        drawn_at: None,
        cuts: proceeds.cuts.clone(),
        basis: proceeds.basis,
        revision: 1,
    };
    // Doc 48 cut EX.1a (Q-48-50): the economy asks a personal bidder's standing of the
    // finished surface at the offer, and the standing finds the deal by its quote, so the
    // quote is written first, under the id the offer is about to mint; a refused offer
    // takes it back.
    let personal = matches!(bidder, BidBuyer::Personal);
    if personal {
        put_quote(ctx, q.clone());
    }
    let contract = match mush_economy::offer_contract(ctx, spec) {
        Ok(contract) => contract,
        Err(e) => {
            if personal {
                del_quote(ctx, quote);
            }
            return Err(sale_refused(ctx.w, &seller, e));
        }
    };
    if contract.0 != peeked {
        let _ = mush_economy::cancel_contract(ctx, contract);
        if personal {
            del_quote(ctx, quote);
        }
        tracing::error!(
            contract = contract.0,
            peeked,
            "market: a sale contract was minted under another id than the one its marker names"
        );
        return Err(MarketError::bad(UNSETTLEABLE));
    }
    q.contract = Some(contract);
    put_quote(ctx, q.clone());
    // 18. The seller accepts in the verb — the economy needs every party, the issuer
    // included (doc 18 §4.3's "no seller accept" is no step asked of the seller).
    match mush_economy::accept_contract(ctx, contract) {
        Ok(AcceptOutcome::Accepted { .. }) => {}
        Ok(AcceptOutcome::NeedsApproval(_)) => {
            let _ = mush_economy::cancel_contract(ctx, contract);
            return Err(MarketError::bad(SELL_NEEDS_APPROVAL));
        }
        Err(e) => {
            let _ = mush_economy::cancel_contract(ctx, contract);
            return Err(MarketError::bad(own_accept_refusal(
                &e,
                quote,
                SELL_NOT_AGREED,
            )));
        }
    }
    // 19. The house accepts programmatically: its escrow, and the activation.
    //
    // Doc 18 cut IC14 row 66 (documented, no behaviour change): the house is a party
    // to every sale into its bid, and the economy's `MAX_LIVE_CONTRACTS_PER_PARTY`
    // counts a sale as one of its live contracts while it is `Active` or
    // `ReadyToSettle`, so the cap bounds a house's concurrent sales. The cap is checked
    // when the contract is offered (step 16's `offer_contract`), not here: past it
    // the seller hears the economy's own cap refusal and nothing is drafted (doc 20b
    // RK-1 corrected this note, which said the accept below refused).
    //
    // Doc 48 cut EX.1a (Q-48-50): a personal bidder accepts by **standing**, and only
    // against its own escrowed bid: the one escrow plan releases the bid's hold, places
    // this sale's escrow and places the rest of the bid again, so the bid draws as it
    // fills. The bid's escrow is the new hold from here.
    let mut listing = listing;
    match &bidder {
        BidBuyer::House(_) => match mush_economy::accept_contract_as(ctx, contract, &house) {
            Ok(AcceptOutcome::Accepted { .. }) => {}
            Ok(AcceptOutcome::NeedsApproval(_)) | Err(_) => {
                let _ = mush_economy::cancel_contract(ctx, contract);
                return Err(MarketError::bad(HOUSE_CANNOT_PAY));
            }
        },
        BidBuyer::Personal => {
            match mush_economy::accept_contract_standing(ctx, contract, &house, listing.escrow) {
                Ok(mush_economy::StandingAccepted {
                    outcome: AcceptOutcome::Accepted { .. },
                    remainder,
                }) => listing.escrow = remainder,
                Ok(_) | Err(_) => {
                    let _ = mush_economy::cancel_contract(ctx, contract);
                    return Err(MarketError::bad(crate::seller::BIDDER_NOT_BUYING));
                }
            }
        }
    }
    // 20. The one deliver leg, through the builder every re-stage uses.
    if !crate::lot::stage(ctx, &paid_leg(&q, &paid, contract)) {
        // The money is escrowed and no leg was staged: the seller asks again with
        // `+market/accept <quote>`, or the contract expires with a refund at its
        // deadline (the Draw precedent).
        tracing::error!(
            quote = quote.0,
            contract = contract.0,
            "market: a sale's deliver leg could not be staged"
        );
    }
    // 21. The bid's intake, committed at activation (it stands at 0 when exhausted).
    commit_quantity(ctx, &listing, quantity);
    // 22. In force.
    q.activated = true;
    q.revision = q.revision.saturating_add(1);
    put_quote(ctx, q);
    if let Some(store) = ctx.w.module_state_mut::<MarketStore>() {
        store.note_trade_started(contract);
    }
    let line = proceeds.line.clone().unwrap_or_else(|| {
        sold_generic(
            ctx,
            &listing,
            &instrument,
            quantity,
            gross,
            net,
            Amount::from_minor(fee_total),
            &proceeds.cuts,
        )
    });
    Ok(BidSale {
        contract,
        quote,
        gross,
        cuts: proceeds.cuts,
        net,
        line,
    })
}

/// Whether a proceeds policy's answer is one the market can settle exactly (cut IC10,
/// lead ruling (b)): at most [`crate::MAX_PROCEEDS_CUTS`] cuts, every one well-formed
/// and paying an existing account in the sale's instrument, Σ cuts ≤ gross, and the
/// line and memo inside their caps.
fn proceeds_valid(
    ctx: &impl Reads,
    p: &crate::module::Proceeds,
    instrument: &InstrumentId,
    gross: Amount,
) -> bool {
    if p.cuts.len() > crate::record::MAX_PROCEEDS_CUTS
        || p.line
            .as_ref()
            .is_some_and(|l| l.len() > crate::module::MAX_SALE_LINE_BYTES)
        || p.memo
            .as_ref()
            .is_some_and(|m| m.len() > crate::module::MAX_PROCEEDS_MEMO_BYTES)
        || p.basis.minor() < 0
    {
        return false;
    }
    let mut total: i64 = 0;
    for cut in &p.cuts {
        if cut.check().is_err()
            || crate::api::account_instrument(ctx, cut.to).as_ref() != Some(instrument)
        {
            return false;
        }
        let Some(next) = total.checked_add(cut.amount.minor()) else {
            return false;
        };
        total = next;
    }
    total <= gross.minor()
}

/// The parts one sale contract is built from (cut IC10).
struct SaleShape<'a> {
    quote: QuoteId,
    listing: &'a Listing,
    /// The bidding principal: a house organization, or a personal bidder (doc 48 cut
    /// EX.1a).
    buyer: &'a PrincipalId,
    /// What it pays from: the vendor's account, or the personal bid's own.
    buyer_account: mush_economy::AccountId,
    seller: ObjId,
    gross: Amount,
    /// The seller's net, then every other payee (doc 48e, exchange G4:
    /// [`crate::fees::bid_sale_payouts`]).
    payouts: Vec<PayoutShare>,
    deadline: i64,
    marker: &'a SmolStr,
}

/// **The sale contract** (doc 18 §4.3, D-18-26; cut IC10): the house escrows the gross,
/// one outcome pays the seller's net and each cut `Exact`, the remainder (none, when the
/// split is exact) returns to the house, and the conditions are the window and
/// `Fact{inventory, inventory.transferred, <marker>}` — so the house's money is paid out
/// only once the goods are in its stores. Deterministic, refunded at the deadline.
fn sale_spec(s: &SaleShape<'_>, memo: Option<&SmolStr>) -> ContractSpec {
    let payouts = s.payouts.clone();
    let deadline = EconomicDeadline {
        clock: EconomicClock::RealUtc,
        at: s.deadline,
    };
    ContractSpec {
        name: sale_name(s.quote, s.listing.id, memo),
        scope: None,
        parties: vec![s.buyer.clone()],
        considerations: vec![ConsiderationSpec {
            account: s.buyer_account,
            amount: s.gross,
        }],
        outcomes: vec![OutcomeTerms {
            name: SmolStr::new_static("delivered"),
            when: vec![0, 1],
            payouts,
            expense_treatment: mush_economy::ExpenseTreatment::None,
            asset_consequences: Vec::new(),
        }],
        remainder_to: s.buyer_account,
        conditions: vec![
            TypedCondition::Before { deadline },
            TypedCondition::Fact {
                fact: mush_economy::ExternalRef {
                    provider: SmolStr::new_static(mush_inventory::NS),
                    kind: SmolStr::new_static(mush_inventory::FACT_TRANSFERRED),
                    id: s.marker.clone(),
                    revision: None,
                },
            },
        ],
        adjudicator: None,
        evidence: vec![EvidenceKind::Before, EvidenceKind::Fact],
        deadline: Some(deadline),
        on_expiry: Expiry::Refund,
        visibility: EconomicVisibility::Parties,
        roles: ContractRoles {
            author: Some(PrincipalId::Object(s.seller)),
            payer: Some(s.buyer.clone()),
            representative: None,
            facilitator: None,
        },
        deterministic: true,
        deliverables: Vec::new(),
    }
}

/// [`SOLD_GENERIC`], filled in with the market's own names and money render.
#[allow(clippy::too_many_arguments)]
fn sold_generic(
    ctx: &Ctx<'_>,
    listing: &Listing,
    instrument: &InstrumentId,
    quantity: u64,
    gross: Amount,
    net: Amount,
    fees: Amount,
    cuts: &[crate::record::ProceedsCut],
) -> String {
    let name = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&listing.catalog).map(|e| e.name.to_string()))
        .unwrap_or_else(|| listing.catalog.code.to_string());
    let money = |a: Amount| crate::commands::money(ctx.w, Some(instrument), a);
    // Doc 48e (exchange G4): a person's bid pays the venue's cut and levy first.
    let fee_text = if fees.minor() > 0 {
        format!("; venue fees {}", money(fees))
    } else {
        String::new()
    };
    let cut_text: String = std::iter::once(fee_text)
        .chain(
            cuts.iter()
                .map(|c| format!("; {} {}", c.label, money(c.amount))),
        )
        .collect();
    SOLD_GENERIC
        .replace("{qty}", &quantity.to_string())
        .replace("{name}", &name)
        .replace("{shop}", &crate::seller::seller_name(ctx.w, listing))
        .replace("{price}", &money(listing.price))
        .replace("{gross}", &money(gross))
        .replace("{cuts}", &cut_text)
        .replace("{net}", &money(net))
}

/// **Ask again for a sale-into-a-bid's hand-over** (doc 18 §4.3, D-18-26; the
/// `restage_draw` precedent of D-18-32; cut IC10). Public because IC11's executor
/// verifies an in-flight sale after a restart through it.
///
/// - `Ok(None)` — not a re-stageable sale: not the actor's, not activated, not a
///   Deliver, settled, no contract, or the contract not `Active`; the caller falls
///   through to its existing answers;
/// - `Err(DELIVER_LANDED)` — (cut IC14 row 3) the leg already landed: its marker is in
///   inventory's applied family, read exactly as the over-sell guard
///   (`delivery_pending`) reads it, **before** the cutoff, so a leg that landed in the
///   last window before `draw_by` is never told "Nothing moved";
/// - `Err(DELIVER_UNCONFIRMED)` — (cut IC14) the marker cannot be read (no lot supply,
///   no marker, an unreadable family): the re-stage cannot know, and says so;
/// - `Err(DELIVER_TOO_LATE)` — no landing, and past the cutoff `draw_by` (real clock):
///   the leg would not be offered at drain;
/// - `Err(<the undeliverable line>)` — the leg could not be staged;
/// - `Ok(Some(contract))` — staged through `paid_leg`: the same contract key and
///   byte-identical parameters as the accept-time leg, so a re-stage after a landing
///   replays as a HIT and moves nothing (the marker is also `transfer_marked`'s replay
///   guard), and one after a refused prepare is prepared again.
///
/// # Errors
///
/// [`MarketError`]; render it with [`crate::refuse_market`].
pub fn restage_deliver(ctx: &mut Ctx<'_>, id: QuoteId) -> Result<Option<ContractId>, MarketError> {
    let Some(q) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote(id).cloned())
    else {
        return Ok(None);
    };
    let Some(may) = may_ask_again(ctx, ctx.actor, &q) else {
        return Ok(None);
    };
    may?;
    let (Some(lot), Some(contract)) = (q.lot.clone(), q.contract) else {
        return Ok(None);
    };
    if !crate::lot::stage(ctx, &paid_leg(&q, &lot, contract)) {
        return Err(MarketError::bad(UNDELIVERABLE));
    }
    Ok(Some(contract))
}

/// **Whether `seller` may ask again now for the hand-over of their sale `q`**: the one gate of
/// [`restage_deliver`] and of `my_sales` in `port.finance`. `None` for a quote that is no sale of
/// theirs into a bid, or one that waits for no goods.
pub fn may_ask_again(
    ctx: &impl Reads,
    seller: ObjId,
    q: &Quote,
) -> Option<Result<(), MarketError>> {
    if q.seller != PrincipalId::Object(seller) || !q.activated || q.settled.is_some() {
        return None;
    }
    let (lot, contract) = (q.lot.as_ref()?, q.contract?);
    let (PaidKind::Deliver, Some(draw_by)) = (lot.kind, lot.draw_by) else {
        return None;
    };
    let economy = ctx.world().module_state::<EconomyStore>()?;
    if economy.snapshot().contract(contract)?.state != ContractState::Active {
        return None;
    }
    // Doc 18 cut IC14 row 3 (lead ruling L3): the marker first, exactly as
    // `delivery_pending` reads it, so a landed leg answers that the goods are in.
    let families = crate::module::lot_supply(ctx.world());
    let landed = lot
        .marker
        .as_ref()
        .zip(families)
        .map(|(marker, families)| ctx.record(&families.applied, marker));
    Some(match landed {
        Some(Ok(Some(_))) => Err(MarketError::bad(DELIVER_LANDED)),
        Some(Ok(None)) if ctx.world().now() > draw_by => Err(MarketError::bad(DELIVER_TOO_LATE)),
        Some(Ok(None)) => Ok(()),
        Some(Err(_)) | None => Err(MarketError::bad(DELIVER_UNCONFIRMED)),
    })
}

/// **Whether the hand-over of `q`, a sale into a bid of `seller`'s, would go through if it were asked
/// for now**: they may ask, the goods lie where they were sold from, and the buyer's store has room.
pub(crate) fn can_hand_over(ctx: &impl Reads, seller: ObjId, q: &Quote) -> bool {
    let Some(lot) = &q.lot else {
        return false;
    };
    let good = &lot.commodity.0;
    matches!(may_ask_again(ctx, seller, q), Some(Ok(())))
        && (lot.lot.is_some()
            || crate::lot::pool_available(ctx, lot.source.0, good)
                .is_ok_and(|lies| lies >= q.quantity))
        && personal_bid_fits(ctx, lot.destination.vault(), good, q.quantity).is_ok()
}

// ---- the settlement ear -----------------------------------------------------

/// What one contract transition does to the market.
///
/// Called from the market's own [`EconomyObserver`](mush_economy::EconomyObserver)
/// and from nowhere else. **Exhaustive and panic-free**: it runs post-commit, in the
/// world task, on the economy's own emission path.
pub(crate) fn on_contract_changed(
    ctx: &mut Ctx<'_>,
    contract: ContractId,
    kind: mush_economy::ContractStateKind,
) {
    use mush_economy::ContractStateKind as K;
    let Some(quote_id) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote_of_contract(contract))
    else {
        return;
    };
    let Some(q) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote(quote_id).cloned())
    else {
        return;
    };
    match kind {
        K::Settled => {
            // **Idempotent** (independent verify fold, R9b): a second `Settled`
            // emission used to re-stamp the row — moving it inside or outside the
            // seven-day window — and hand the goods over a second time. It was
            // protected only by `put_contract` emitting on a state *change* and by
            // `republish_settlements`' `is_public()` filter, i.e. by a market purchase
            // being `Parties`, and not by the code that does it.
            if q.settled.is_some() {
                return;
            }
            // The trade-tape row's **authority** is the economy's own contract state,
            // read here and re-read by every projection: the row records the
            // transaction the settlement landed on, and a projection counts it only
            // while the journal still agrees.
            let settled = ctx
                .w
                .module_state::<EconomyStore>()
                .and_then(|s| s.snapshot().contract(contract).map(|c| c.state));
            let Some(ContractState::Settled { transaction }) = settled else {
                return;
            };
            stamp_settlement(ctx, &q, transaction);
            crate::module::deliver(ctx, &q, contract);
            // Doc 18 cut IC10 (lead ruling (e)): one sale into a bid settled — the
            // proceeds policy is told exactly once, behind the `q.settled` guard above.
            // A settlement healed at boot is folded on the market's first sweep instead
            // (doc 18 cut IC14 row 9: `boot::fold_healed_sales`), since the game's store
            // is not loaded when the market boots.
            settled_sale(ctx, &q, contract);
        }
        K::Cancelled | K::Expired => {
            // Doc 18 cut IC7: an activated Draw quote whose mirror has not seen its goods
            // move can only be released after reading its durable receipt, and this ear
            // runs on the emitting module's context (the economy's sweep, for an expiry),
            // where `Ctx::action_state`'s owner scope refuses the market's own family. So
            // it is left exactly as it is, and the draw mirror on the market's own sweep
            // (`boot::reconcile_draws`) releases it within one lap, reading the receipt
            // where the read is the market's to make.
            //
            // Doc 18 cut IC10: an activated, unsettled sale into a bid is deferred the
            // same way — whether its goods moved is its marker in inventory's applied
            // family, read only from the market's own contexts.
            if awaits_receipt_read(&q) {
                return;
            }
            // The goods come back, the maker's window gets its budget back, and the
            // quote is forgotten: a closed record is deleted, so a quote/cancel loop
            // mints no permanent documents.
            release_quote(ctx, &q);
        }
        K::Draft | K::Offered | K::Active | K::ReadyToSettle | K::Disputed => {}
    }
}

/// Stamp the trade-tape row on a quote whose contract really settled.
///
/// `Settlement.at` is the **transaction's own `posted_at`**, never `now` (independent
/// verify fold, R9b): a settlement healed at boot and stamped here would otherwise
/// carry the boot's clock, which moves the row inside the projection's window and makes
/// the published tape a function of when the server restarted.
pub(crate) fn stamp_settlement(
    ctx: &mut Ctx<'_>,
    q: &Quote,
    transaction: mush_economy::TransactionId,
) {
    let at = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.transaction(transaction).map(|t| t.posted_at))
        .unwrap_or_else(|| ctx.w.now());
    let mirrored_drawn = q.contract.and_then(|contract| {
        ctx.w
            .module_state_mut::<MarketStore>()
            .and_then(|s| s.drawn_mirror.remove(&contract))
    });
    if let Some(contract) = q.contract
        && let Some(store) = ctx.w.module_state_mut::<MarketStore>()
    {
        let fallback_secs = q.lot.as_ref().map(|lot| at.saturating_sub(lot.accepted_at));
        store.observe_trade_settled(contract, fallback_secs);
    }
    put_quote(
        ctx,
        Quote {
            drawn_at: q.drawn_at.or(mirrored_drawn),
            settled: Some(Settlement { transaction, at }),
            revision: q.revision.saturating_add(1),
            ..q.clone()
        },
    );
}

/// Undo one quote's activation: the goods return, the maker's window gets its budget
/// back, and the row is forgotten.
///
/// `del_quote` is the guard that makes it **idempotent** (independent verify fold, R2):
/// a boot reconcile that runs twice cannot double-restore, because the second pass has
/// no quote to key on. A quote whose deal never came into force gives nothing back,
/// because nothing was taken (R9).
///
/// **The no-relist guard** (doc 18 cut IC7, F1 defence in depth). `on_contract_changed`
/// and `reconcile_contracts` both unwind through here, so this is the one place a
/// Draw's listing could be restored over goods that already left. For an activated
/// Draw quote it first decides whether the goods moved — the mirror (`drawn_at`), else
/// the durable receipt; an unreadable receipt counts as moved, because under-listing is
/// safe and phantom stock is not — and when they moved it skips the restore, gives the
/// budgets back, forgets the row, and pages once. With the cutoff this is unreachable in
/// ordinary running; it exists for a mirror starved past the margin. The receipt read is
/// owner-scoped, so an undrawn Draw is released only from a context the market owns (its
/// sweep's mirror arm and its boot reconcile); the settlement ear defers it
/// ([`awaits_receipt_read`]).
pub(crate) fn release_quote(ctx: &mut Ctx<'_>, q: &Quote) {
    if let Some(contract) = q.contract
        && let Some(store) = ctx.w.module_state_mut::<MarketStore>()
    {
        store.active_trade_starts.remove(&contract);
    }
    if q.activated {
        let moved = goods_moved(ctx, q);
        if let Some(contract) = q.contract
            && let Some(store) = ctx.w.module_state_mut::<MarketStore>()
        {
            store.drawn_mirror.remove(&contract);
        }
        if moved == GoodsMoved::No {
            restore_quantity(ctx, q);
        } else if q.lot.as_ref().is_some_and(|l| l.kind == PaidKind::Deliver) {
            // Doc 18 cut IC10: a sale into a bid whose goods reached the house while its
            // contract lapsed unpaid — the bid is not restored over goods it received,
            // and staff settle the seller by hand. Cut IC14 row 13: an unconfirmed
            // hand-over says so (still not restored: under-listing is the safe side,
            // lead ruling L5).
            deliver_lapsed_page(ctx, q, moved);
        } else {
            let contract = q.contract.unwrap_or(ContractId(0));
            if moved == GoodsMoved::Unknown {
                tracing::error!(
                    quote = q.id.0,
                    contract = contract.0,
                    "market: a Draw's receipt could not be read and its contract lapsed \
                     unpaid; the listing is not restored"
                );
            } else {
                tracing::error!(
                    quote = q.id.0,
                    contract = contract.0,
                    "market: a Draw's goods moved and its contract lapsed unpaid; the listing \
                     is not restored"
                );
            }
            // An activated quote always names its contract, so the page always has its
            // subject; the arm without one only logs.
            if let Some(contract) = q.contract {
                mush_economy::open_escalation(
                    ctx,
                    mush_economy::EscalationKind::BootReconciliation,
                    mush_economy::EscalationSubject::Contract(contract),
                    lapsed_page_text(PaidKind::Draw, moved, q.id, contract),
                    vec![
                        format!("@contract/show #{contract}"),
                        format!(
                            "@market/catalog show {}:{}",
                            q.catalog.ruleset, q.catalog.code
                        ),
                    ],
                );
            }
        }
        charge_budgets(ctx, q, -1);
    }
    del_quote(ctx, q.id);
}

/// Whether releasing `q` needs its durable draw receipt read (doc 18 cut IC7): an
/// activated Draw quote whose mirror (`drawn_at`) has not yet seen its goods move. Such a
/// quote is released only where the market's own typed state may be read — the mirror arm
/// of its sweep and its boot reconcile — never from the settlement ear.
///
/// Doc 18 cut IC10: an activated, unsettled sale into a bid (`PaidKind::Deliver`) too —
/// its marker is read through `Ctx::action_state` on the market's own contexts only.
pub(crate) fn awaits_receipt_read(q: &Quote) -> bool {
    q.activated
        && match q.lot.as_ref().map(|l| l.kind) {
            // Doc 48e (exchange G2): a hold-backed sale awaits its receipt as a Draw does.
            Some(PaidKind::Draw | PaidKind::Hold) => q.drawn_at.is_none(),
            Some(PaidKind::Deliver) => q.settled.is_none(),
            None => false,
        }
}

/// Tell the proceeds policy one sale into a bid settled (doc 18 cut IC10), or a person's lot
/// ask whose quote froze a share (doc 48e, exchange G5: the Co-op's chartered asks), and
/// notify `settled_purchase` for settled lot purchases (Draw / Hold) so rulesets can track
/// per-hold acquisition cost basis. A no-op with no policy wired.
pub(crate) fn settled_sale(ctx: &mut Ctx<'_>, q: &Quote, contract: ContractId) {
    // Notify ruleset cost-basis tracking for every settled lot purchase (Draw or Hold ask).
    if let (Some(lot), Some(policy)) = (q.lot.as_ref(), crate::module::proceeds_policy(ctx.w))
        && matches!(lot.kind, PaidKind::Draw | PaidKind::Hold)
    {
        policy.settled_purchase(
            ctx,
            &crate::module::SettledPurchase {
                quote: q.id,
                contract,
                buyer: &q.buyer,
                seller: &q.seller,
                market: &q.market,
                destination: lot.destination.0,
                commodity: &lot.commodity.0,
                quantity: q.quantity,
                price: q.price,
                accepted_at: lot.accepted_at,
            },
        );
    }
    // Doc 50 unit LW.3 (Q-50-66): a private sale of a lot is told to the policy on its own.
    if q.visibility == crate::record::MarketVisibility::Hidden
        && let (Some(lot), Some(policy)) = (q.lot.as_ref(), crate::module::proceeds_policy(ctx.w))
    {
        policy.private_sale(
            ctx,
            &crate::module::PrivateSale {
                quote: q.id,
                seller: &q.seller,
                buyer: &q.buyer,
                market: &q.market,
                commodity: &lot.commodity.0,
                quantity: q.quantity,
                price: q.price,
                destination: lot.destination.0,
                lot: lot.lot,
            },
        );
    }
    let Some(lot) = q
        .lot
        .as_ref()
        .filter(|l| l.kind == PaidKind::Deliver || !q.cuts.is_empty() || q.basis.minor() > 0)
    else {
        return;
    };
    let Some(policy) = crate::module::proceeds_policy(ctx.w) else {
        return;
    };
    // Doc 18 cut IC14 row 8 (lead ruling L7): an overflowing gross folds nothing and
    // logs — never a saturated figure into the enrolment's counters.
    let Some(gross) = sale_gross(q) else {
        tracing::error!(
            quote = q.id.0,
            contract = contract.0,
            "market: a settled sale's gross overflows; the proceeds policy is not told"
        );
        return;
    };
    policy.settled(
        ctx,
        &crate::module::SettledSale {
            quote: q.id,
            house: &q.buyer,
            contract,
            seller: &q.seller,
            source: lot.source.0,
            commodity: &lot.commodity.0,
            quantity: q.quantity,
            price: q.price,
            gross,
            cuts: &q.cuts,
            basis: q.basis,
        },
    );
}

/// A sale's gross, `price × quantity` in minor units, or `None` when it does not fit
/// (doc 18 cut IC14 row 8): checked, never saturated.
fn sale_gross(q: &Quote) -> Option<Amount> {
    gross_of(q.quantity, q.price)
}

/// `price × quantity`, checked ([`sale_gross`]'s arithmetic, unit-tested without a
/// whole `Quote`).
fn gross_of(quantity: u64, price: Amount) -> Option<Amount> {
    i64::try_from(quantity)
        .ok()
        .and_then(|n| price.minor().checked_mul(n))
        .map(Amount::from_minor)
}

/// The page a sale into a bid raises when its goods reached the house and its contract
/// lapsed unpaid (doc 18 cut IC10): the bid is not restored and the seller was not paid.
fn deliver_lapsed_page(ctx: &mut Ctx<'_>, q: &Quote, moved: GoodsMoved) {
    let contract = q.contract.unwrap_or(ContractId(0));
    if moved == GoodsMoved::Unknown {
        tracing::error!(
            quote = q.id.0,
            contract = contract.0,
            "market: a sale's hand-over could not be confirmed and its contract lapsed unpaid; \
             the bid is not restored"
        );
    } else {
        tracing::error!(
            quote = q.id.0,
            contract = contract.0,
            "market: a sale's goods reached the house and its contract lapsed unpaid; the bid \
             is not restored"
        );
    }
    let Some(contract) = q.contract else {
        return;
    };
    let destination = q.lot.as_ref().map_or(0, |l| l.destination.vault().0);
    mush_economy::open_escalation(
        ctx,
        mush_economy::EscalationKind::BootReconciliation,
        mush_economy::EscalationSubject::Contract(contract),
        lapsed_page_text(PaidKind::Deliver, moved, q.id, contract),
        vec![
            format!("@contract/show #{contract}"),
            format!("@inv/show {destination}"),
        ],
    );
}

/// **Whether an activated quote's goods moved** (doc 18 cut IC7; a three-way answer
/// since cut IC14 row 13, named so to avoid `mush_inventory::Moved`). `Unknown` — no
/// lot supply, no marker, no contract, an unreadable family or receipt, or a sale's
/// marker absent past inventory's retention horizon (cut IC14 row 1) — is still
/// **treated as moved** by [`release_quote`] (under-listing is safe; phantom stock is
/// not, lead ruling L5); only the page's words differ, so a page never claims goods
/// moved when it could not tell.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum GoodsMoved {
    /// The mirror, the receipt or the marker says the goods moved.
    Yes,
    /// They did not (and every quote that is neither a Draw nor a Deliver).
    No,
    /// It could not be read, or a sale's marker is absent past the retention horizon
    /// (cut IC14 row 1); treated as moved.
    Unknown,
}

/// Whether an activated quote's goods **left the listing for good** (doc 18 cut IC7):
/// [`GoodsMoved::Yes`] for a Draw quote whose mirror or durable receipt says it moved,
/// or a sale into a bid whose marker is written; [`GoodsMoved::Unknown`] when that
/// cannot be read, or when a sale's marker is absent once its deal is older than
/// [`mush_inventory::MARKER_RETENTION_SECS`] (absence no longer tells: the marker may
/// have been retired; cut IC14 row 1) — fail closed, treated as moved;
/// [`GoodsMoved::No`] otherwise, and for every other quote, which restores exactly as
/// before IC7.
fn goods_moved(ctx: &Ctx<'_>, q: &Quote) -> GoodsMoved {
    // Doc 18 cut IC10: a sale into a bid moved when its marker is in inventory's applied
    // family; an unreadable family, no lot supply or no marker cannot tell.
    if let Some(lot) = q.lot.as_ref().filter(|l| l.kind == PaidKind::Deliver) {
        let (Some(marker), Some(families)) =
            (lot.marker.as_ref(), crate::module::lot_supply(ctx.w))
        else {
            return GoodsMoved::Unknown;
        };
        return match ctx.action_state(&families.applied, marker) {
            Ok(Some(_)) => GoodsMoved::Yes,
            // Doc 18 cut IC14 row 1: an absent marker means "never written" only inside
            // inventory's retention horizon. Past it the marker may have been retired
            // from its source's ring (a sale disputed for days, its hold moving on), so
            // absence no longer tells: unconfirmed, paged, never restored (L5). The
            // marker's ring stamp is its offer's real second, never before
            // `accepted_at`, so no marker this sale wrote is retired before this.
            Ok(None) if marker_horizon_passed(ctx.w.now(), lot.accepted_at) => GoodsMoved::Unknown,
            Ok(None) => GoodsMoved::No,
            Err(_) => GoodsMoved::Unknown,
        };
    }
    if !q.lot.as_ref().is_some_and(|l| l.kind == PaidKind::Draw) {
        return GoodsMoved::No;
    }
    if q.drawn_at.is_some() {
        return GoodsMoved::Yes;
    }
    let Some(contract) = q.contract else {
        // An activated quote always names its contract (the link is written before
        // either acceptance); one that does not cannot be checked.
        return GoodsMoved::Unknown;
    };
    if ctx
        .w
        .module_state::<MarketStore>()
        .is_some_and(|s| s.drawn_mirror.contains_key(&contract))
    {
        return GoodsMoved::Yes;
    }
    match crate::lot::draw_receipt(ctx, contract) {
        Ok(Some(_)) => GoodsMoved::Yes,
        Ok(None) => GoodsMoved::No,
        Err(_) => GoodsMoved::Unknown,
    }
}

/// **Whether a sale's marker may already have been retired** (doc 18 cut IC14 row 1):
/// `now` (real seconds) is at or past `accepted_at` +
/// [`mush_inventory::MARKER_RETENTION_SECS`]. Inventory retires a marker only once its
/// ring entry — stamped with its offer's real second, never earlier than the deal's
/// `accepted_at` — is that old, so before this an absent marker was never written.
fn marker_horizon_passed(now: i64, accepted_at: i64) -> bool {
    now >= accepted_at.saturating_add(mush_inventory::MARKER_RETENTION_SECS)
}

/// The staff page a lapsed, activated Draw or Deliver quote opens (doc 18 cut IC7 /
/// IC10; worded by what is known since cut IC14 row 13): the `Yes` texts are the IC7
/// and IC10 ones unchanged; `Unknown` says the movement is not confirmed. A `No` never
/// pages (the listing is restored), and renders as `Yes` would if asked.
fn lapsed_page_text(
    kind: PaidKind,
    moved: GoodsMoved,
    quote: QuoteId,
    contract: ContractId,
) -> String {
    match (kind, moved) {
        (PaidKind::Deliver, GoodsMoved::Unknown) => format!(
            "market quote #{quote}'s hand-over could not be confirmed; contract #{contract} \
             lapsed unpaid and the bid was not restored. Check whether the goods reached the \
             house before settling the seller."
        ),
        (PaidKind::Deliver, GoodsMoved::Yes | GoodsMoved::No) => format!(
            "market sale quote #{quote}'s goods reached the house but contract #{contract} \
             lapsed unpaid, so the bid was not restored. The seller was not paid; settle it by \
             hand."
        ),
        (PaidKind::Draw | PaidKind::Hold, GoodsMoved::Unknown) => format!(
            "market quote #{quote}'s draw receipt could not be read, so whether its goods were \
             drawn is not confirmed; contract #{contract} lapsed unpaid and the listing was not \
             restored. The payment came back."
        ),
        (PaidKind::Draw | PaidKind::Hold, GoodsMoved::Yes | GoodsMoved::No) => format!(
            "market quote #{quote}'s goods were drawn but contract #{contract} lapsed unpaid, so \
             the listing was not restored. The buyer holds the goods and the payment came back."
        ),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// **The one asset sale's shape** (doc 48 cut EX.2, Q-48-7; D-18-21): the buyer issues,
    /// authors and pays; the seller is the one party; the price is escrowed whole from the
    /// buyer and paid whole to the seller once the seller still holds the title, the window is
    /// open and every pinned fact is true; the title passes seller to buyer; deterministic; a
    /// lapsed window refunds.
    #[test]
    fn ex2_the_one_asset_sale_is_the_buyout_shape_with_its_facts() {
        let seller = PrincipalId::Object(ObjId(3));
        let buyer = PrincipalId::Object(ObjId(4));
        let (sa, ba) = (mush_economy::AccountId(30), mush_economy::AccountId(40));
        let pin = asset_state_fact(ObjId(9), 77);
        let terms = AssetSaleTerms {
            name: SmolStr::new_static("a sale"),
            outcome: SmolStr::new_static("sold"),
            object: ObjId(9),
            seller: seller.clone(),
            seller_account: sa,
            buyer: buyer.clone(),
            buyer_account: ba,
            price: Amount::from_minor(500),
            deadline: 1_000,
            others: Vec::new(),
            facts: vec![pin.clone()],
        };
        let spec = asset_sale_spec(&terms);
        assert_eq!(spec.parties, vec![seller.clone()]);
        assert_eq!(spec.scope, None, "the buyer issues");
        assert_eq!(spec.roles.author, Some(buyer.clone()));
        assert_eq!(spec.roles.payer, Some(buyer.clone()));
        assert_eq!(spec.considerations.len(), 1);
        assert_eq!(spec.considerations[0].account, ba);
        assert_eq!(spec.considerations[0].amount, Amount::from_minor(500));
        let window = EconomicDeadline {
            clock: EconomicClock::RealUtc,
            at: 1_000,
        };
        assert_eq!(
            spec.conditions,
            vec![
                TypedCondition::TitleHeld {
                    object: ObjId(9),
                    by: seller.clone(),
                },
                TypedCondition::Before { deadline: window },
                TypedCondition::Fact { fact: pin },
            ]
        );
        assert_eq!(
            spec.evidence,
            vec![
                EvidenceKind::TitleHeld,
                EvidenceKind::Before,
                EvidenceKind::Fact
            ]
        );
        assert_eq!(spec.outcomes.len(), 1);
        let outcome = &spec.outcomes[0];
        assert_eq!(outcome.when, vec![0, 1, 2], "every condition");
        assert_eq!(outcome.payouts.len(), 1);
        assert_eq!(outcome.payouts[0].to, sa);
        assert_eq!(
            outcome.payouts[0].share,
            Share::Exact(Amount::from_minor(500))
        );
        assert_eq!(outcome.asset_consequences, vec![0]);
        assert_eq!(spec.remainder_to, ba);
        assert_eq!(spec.deadline, Some(window));
        assert_eq!(spec.on_expiry, Expiry::Refund);
        assert!(spec.deterministic);
        assert_eq!(spec.adjudicator, None);
        assert_eq!(
            spec.deliverables,
            vec![Deliverable::TitleTransfer {
                object: ObjId(9),
                from: seller,
                to: buyer,
            }]
        );
        // With no facts, exactly the title and the window.
        let bare = asset_sale_spec(&AssetSaleTerms {
            facts: Vec::new(),
            ..terms
        });
        assert_eq!(bare.conditions.len(), 2);
        assert_eq!(bare.outcomes[0].when, vec![0, 1]);
    }

    /// **The quote's state pin rides the wire only when set** (doc 48 cut EX.2): a quote
    /// written before EX.2 reads with no pin, and one with none writes no `state` key.
    #[test]
    fn ex2_the_state_pin_is_optional_on_the_wire() {
        let old: crate::record::ObservedRevisions = serde_json::from_value(serde_json::json!({
            "definition_version": 1, "listing": 2, "artefact": null
        }))
        .expect("an old stamp reads");
        assert_eq!(old.state, None);
        let text = serde_json::to_string(&old).expect("writes");
        assert!(!text.contains("state"), "{text}");
        let pinned = crate::record::ObservedRevisions {
            state: Some(77),
            ..old
        };
        let text = serde_json::to_string(&pinned).expect("writes");
        let back: crate::record::ObservedRevisions = serde_json::from_str(&text).expect("reads");
        assert_eq!(back.state, Some(77));
    }

    /// Doc 18 cut IC14 row 13: the lapsed-quote page says "could not confirm" when it
    /// could not, for both kinds; the confirmed texts are the IC7 / IC10 ones.
    #[test]
    fn ic14_the_lapsed_page_says_what_is_known() {
        let (q, c) = (QuoteId(7), ContractId(9));
        assert_eq!(
            lapsed_page_text(PaidKind::Draw, GoodsMoved::Yes, q, c),
            "market quote #7's goods were drawn but contract #9 lapsed unpaid, so the listing \
             was not restored. The buyer holds the goods and the payment came back."
        );
        assert_eq!(
            lapsed_page_text(PaidKind::Draw, GoodsMoved::Unknown, q, c),
            "market quote #7's draw receipt could not be read, so whether its goods were drawn \
             is not confirmed; contract #9 lapsed unpaid and the listing was not restored. The \
             payment came back."
        );
        assert_eq!(
            lapsed_page_text(PaidKind::Deliver, GoodsMoved::Yes, q, c),
            "market sale quote #7's goods reached the house but contract #9 lapsed unpaid, so \
             the bid was not restored. The seller was not paid; settle it by hand."
        );
        assert_eq!(
            lapsed_page_text(PaidKind::Deliver, GoodsMoved::Unknown, q, c),
            "market quote #7's hand-over could not be confirmed; contract #9 lapsed unpaid and \
             the bid was not restored. Check whether the goods reached the house before \
             settling the seller."
        );
    }

    /// Doc 18 cut IC14 row 1 (review F1): absence of a sale's marker tells only inside
    /// inventory's retention horizon, measured from the deal's `accepted_at`.
    #[test]
    fn ic14_the_marker_horizon_is_the_retention_from_acceptance() {
        let accepted = 10_000;
        let horizon = accepted + mush_inventory::MARKER_RETENTION_SECS;
        assert!(!marker_horizon_passed(accepted, accepted));
        assert!(!marker_horizon_passed(horizon - 1, accepted));
        assert!(marker_horizon_passed(horizon, accepted));
        assert!(
            marker_horizon_passed(i64::MAX, i64::MAX),
            "saturating, never wraps"
        );
    }

    /// Doc 18 cut IC14 row 8: a gross that does not fit is `None`, never saturated.
    #[test]
    fn ic14_an_overflowing_gross_is_none() {
        let price = Amount::from_minor(2_800);
        assert_eq!(gross_of(u64::MAX, price), None);
        assert_eq!(
            gross_of(u64::MAX / 2, price),
            None,
            "fits i64, overflows the product"
        );
        assert_eq!(gross_of(20, price), Some(Amount::from_minor(56_000)));
    }

    #[test]
    fn t2a_maker_spread_scales_in_i128_and_refuses_overflow() {
        let mut store = MarketStore::default();
        let market = crate::ids::MarketId::new("default").unwrap();
        let source_id = crate::ids::MarketSourceId(1);
        store.sources.insert(
            source_id,
            crate::record::MarketSource {
                id: source_id,
                principal: mush_org::OrgId(1),
                market: market.clone(),
                cash: mush_economy::AccountId(1),
                inventory: mush_economy::VaultId(1),
                spread: 100, // +10% (factor = 1100 / 1000)
                volume_budget: Amount::from_minor(i64::MAX),
                loss_budget: Amount::from_minor(i64::MAX),
                window: 86_400,
                volume_used: Amount::ZERO,
                loss_used: Amount::ZERO,
                window_started: 0,
                halted: false,
                revision: 1,
            },
        );
        let make_listing = |minor: i64| Listing {
            id: ListingId(1),
            seller: PrincipalId::Organization(mush_org::OrgId(1)),
            vendor: crate::ids::VendorId(1),
            market: market.clone(),
            catalog: mush_economy::CatalogRef {
                ruleset: "test".into(),
                code: "x".into(),
            },
            definition_version: 1,
            source: Supply::Market { source: source_id },
            object: None,
            price: Amount::from_minor(minor),
            quantity: 10,
            visibility: crate::record::MarketVisibility::Public,
            expires: EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: 100_000,
            },
            revision: 1,
            draw: Some(false),
            account: None,
            private_to: None,
            escrow: None,
        };

        // Previously `i64::saturating_mul(1100) / 1000` collapsed i64::MAX / 2 to i64::MAX / 1000 (~0.2% of value).
        let big = i64::MAX / 2;
        let expected = i64::try_from((i128::from(big) * 1_100) / 1_000).unwrap();
        let l_big = make_listing(big);
        assert_eq!(
            checked_price_for(&l_big, Some(&store)),
            Some(Amount::from_minor(expected))
        );
        assert_eq!(
            price_for(&l_big, Some(&store)),
            Amount::from_minor(expected)
        );

        // When the spread-adjusted price truly exceeds i64::MAX, checked_price_for refuses
        // (`None`) while display `price_for` clamps to i64::MAX rather than collapsing.
        let l_max = make_listing(i64::MAX);
        assert_eq!(checked_price_for(&l_max, Some(&store)), None);
        assert_eq!(
            price_for(&l_max, Some(&store)),
            Amount::from_minor(i64::MAX)
        );
    }

    #[test]
    fn t2a_checked_total_booked_loss_and_maker_budget_refuse_overflow() {
        assert_eq!(
            checked_total_for(Amount::from_minor(i64::MAX / 2), 3),
            None,
            "price * qty overflow must return None"
        );
        assert_eq!(checked_total_for(Amount::from_minor(1_000), u64::MAX), None);
        assert_eq!(
            checked_total_for(Amount::from_minor(1_000), 5),
            Some(Amount::from_minor(5_000))
        );

        let entry = crate::record::CatalogEntry {
            catalog: mush_economy::CatalogRef {
                ruleset: "test".into(),
                code: "x".into(),
            },
            pack: "test".into(),
            definition_version: 1,
            name: "X".into(),
            baseline: Some(Amount::from_minor(i64::MAX)),
            legality: crate::record::Legality::Legal,
            availability: crate::record::AvailabilityRule::None,
            representation: Representation::Instrument,
            rules_ref: None,
            stackable: true,
            tags: std::collections::BTreeSet::new(),
        };
        assert_eq!(
            checked_booked_loss(&entry, Amount::from_minor(1), 2),
            None,
            "loss overflow must return None"
        );
        assert_eq!(
            checked_booked_loss(&entry, Amount::from_minor(i64::MAX), 5),
            Some(Amount::ZERO)
        );

        // Even with i64::MAX budgets, overflowing `volume_used + total` or `loss_used + loss`
        // must refuse rather than silently saturating at i64::MAX <= i64::MAX.
        let maker = crate::record::MarketSource {
            id: crate::ids::MarketSourceId(1),
            principal: mush_org::OrgId(1),
            market: crate::ids::MarketId::new("default").unwrap(),
            cash: mush_economy::AccountId(1),
            inventory: mush_economy::VaultId(1),
            spread: 0,
            volume_budget: Amount::from_minor(i64::MAX),
            loss_budget: Amount::from_minor(i64::MAX),
            window: 86_400,
            volume_used: Amount::from_minor(i64::MAX - 5),
            loss_used: Amount::from_minor(i64::MAX - 5),
            window_started: 0,
            halted: false,
            revision: 1,
        };
        assert_eq!(
            maker.refuses(Amount::from_minor(10), Amount::ZERO),
            Some("volume")
        );
        assert_eq!(
            maker.refuses(Amount::ZERO, Amount::from_minor(10)),
            Some("loss")
        );
        assert_eq!(
            maker.refuses(Amount::from_minor(5), Amount::from_minor(5)),
            None
        );
    }
}
