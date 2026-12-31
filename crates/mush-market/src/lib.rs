//! `mush-market` — the **neutral market** (E6c, `docs/design/08f` §5).
//!
//! Bounded catalogs and content packs, listings, buyer-as-issuer quotes with declared
//! expiry clocks, vendors from stock / market source / procurement, NPC market makers
//! with explicit budgets, and — first, because everything else could leak into it —
//! **the safe aggregate public projection**.
//!
//! ## Game-neutral, and that is a dependency claim
//!
//! `mush-market → {core, org, economy, inventory, roll}` plus
//! serde/serde_json/smol_str/tracing, and **nothing else**: no `mush-party`, no
//! `mush-canon`, no ruleset edge. Nothing in this crate names a run, a fence, nuyen or
//! a runner (answer 20 — it must serve WoD and TacSim too). The economy never depends
//! on the market (doc 08 D11, doc 10 §14), so `cargo tree -p mush-market` is the test
//! of both halves, and `tests/e7r2.rs` is its checked-in half.
//!
//! **`mush-inventory` is E7 residue pass 2's one new edge** (10b §15.1 item 3, §15.5
//! (a′)), and it runs in the direction 10b §3.2 always intended. It exists so a
//! `Supply::Lot` listing can reserve, consume and release the quantity it advertises
//! through cut 2's **own** exported verbs on the **delegated** path — the composition
//! root names `"market"` in `InventoryModule::with_quantity_delegates`, exactly as it
//! has named `"industry"` since cut 3 — rather than by defining a second quantity
//! authority here. No `InventoryVerb` is added, no `ENGINE_OWNED_RESERVATIONS` entry is
//! registered, and `mint_origin` is called nowhere in this crate.
//!
//! Prices, availability, legality and what an item *means* are the ruleset's, and
//! they arrive through three wiring-frozen tables — [`CatalogSource`],
//! [`AvailabilityProvider`] and [`DeliveryProvider`] — never through a ruleset edge.
//!
//! M7 additionally reads the generic Roll owner's original-mind records through
//! its registered source-free service. The optional typed offer providers never
//! use commodity delivery or a legacy quote id to establish licence authority.
//! The dependency is Market -> Roll; Economy still does not depend on Market.
//!
//! ## The gate (§5.3, D-E6-14, doc 10 §14(b))
//!
//! *Two worlds differing only in state the viewer may not see produce byte-identical
//! public output.* [`MarketStore::projection`] takes **no viewer argument** — that
//! signature is the proof — and is folded only over the public set; last trade and
//! volume come from **settled journal transactions** re-checked against the economy's
//! own `ContractState::Settled`; depth is bucketed into [`DEPTH_BUCKETS`] levels and
//! never published per seller; and the whole per-viewer surface is the listing list,
//! through the existence-hiding renderer. `crate::projection`'s module header
//! states the five parts in full.
//!
//! ## What this crate does **not** do
//!
//! - **A quote reserves nothing.** A quote is a price with an expiry; a listing's
//!   quantity decrements at contract **activation** and nowhere else (OPEN 4). This
//!   crate still defines **no reservation family** and no new `Hold` field — 08i §4
//!   rule 1's exemption covers neither — and doc 10 T4 keeps E4 `Hold`s money-only.
//!   *E7r2 P1 narrows the sentence and does not delete it:* a `Supply::Lot` listing
//!   **does** reserve, on `mush-inventory`'s own `ReservationBook` through the
//!   delegated families, because it advertises finite matter another owner is the
//!   truth for rather than a counter of this crate's own. The divergence is recorded
//!   in 08f §5.6 and in the [`Supply::Lot`] doc comment.
//! - **It still defines no `Lot`.** [`Representation::Lot`] is catalog **policy**
//!   (D-E6-12) and the record is `mush-inventory`'s, with a different field list (10b
//!   §3.2, Q2D). What E7r2 P1 lifted is the *refusal*, not the ownership: this crate
//!   holds an opaque [`LotEndpoint`] and [`LotCommodity`] handle and reaches every
//!   quantity through cut 2's exported verbs, so there is still exactly one definition
//!   of a lot in the tree and exactly one place its arithmetic lives.
//! - **It adds no settlement machinery.** Accepting a quote drafts an ordinary E4b2
//!   contract; `Deliverable::TitleTransfer` is E4's own; everything else is delivered
//!   by a registered provider through the economy's existing seams.
//! - **It moves no money itself.** Every escrow, payout and drip is an E4 act under an
//!   E4 authority, and no `@contract`, `@obligation`, `@asset`, `@vault` or `@org`
//!   command is ever dispatched from a handler here.
//!
//! ## What is where
//!
//! | file | what |
//! |---|---|
//! | `projection.rs` | **the gate** — [`Projection`], the argument-free fold, bucketed depth |
//! | `record.rs` | the five families, their caps, and the `TryFrom` wires that re-run them |
//! | `store.rs` | [`MarketStore`], the keys, the single write paths, the total [`load`] |
//! | `api.rs` | the catalog, vendors, listings, makers, and the per-viewer page |
//! | `trade.rs` | quotes, the buyer-as-issuer purchase, `+market/sell` (the object arm and doc 18 cut IC10's lot arm, [`sell_into_bid`]), the settlement ear |
//! | `boot.rs` | the boot reconcile against the economy's healed contracts, and the bounded sweep |
//! | `module.rs` | [`MarketModule`], the three wiring-frozen tables, [`MarketObserver`], doc 18 cut IC7's two market seams ([`VenueGate`] with [`Presence`], [`CapacityProvider`]) and cut IC10's [`ProceedsPolicy`] |
//! | `facts.rs` | doc 18 cut IC7's [`MarketFactProvider`] — `market.lot.drawn`, answered from the draw-receipt mirror |
//! | `commands.rs` | `+market` and `@market` |
//!
//! ## Wiring
//!
//! ```ignore
//! // AFTER mush-economy (it validates listings against real accounts, assets and
//! // vaults at boot) and BEFORE the rulesets, which register into its tables.
//! Box::new(mush_market::MarketModule::new()
//!     .with_catalog_sources(..)
//!     .with_availability(..)
//!     .with_delivery(..)),
//! ```
//!
//! and `mush_market::MarketObserver` into `EconomyModule::with_observers`, which is
//! how a settlement reaches the trade tape.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(
    clippy::unwrap_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

// The deny above has no test exemption for `panic_in_result_fn`, so a test or
// fixture helper that returns `Result` checks with `check!`/`check_eq!`/
// `check_ne!` — its asserts as early `Err` returns. Declared before every other
// module because `macro_rules!` is textually scoped.
#[cfg(test)]
#[macro_use]
mod test_checks;

mod api;
mod boot;
mod buy;
mod commands;
pub use buy::{BUY_NOTHING_WAITING, BUY_USAGE, QUOTE_HINT};
pub use commands::{ACCEPT_SIGNS, ListingSummary, summarize_listing};
mod facts;
pub mod fees;
pub mod history;
mod ids;
pub mod interface;
mod lot;
pub mod mind_commands;
pub mod mind_entitlement;
pub mod mind_paid_resale;
pub mod mind_renewal;
pub mod mind_trade;
mod module;
mod projection;
mod record;
// Doc 48 cut EX.1a: the personal seller, its sentences and the standing-acceptance seam.
pub(crate) mod renewal_twin;
pub mod seller;
pub mod services;
mod store;
mod trade;

pub use api::{
    DEFAULT_LISTING_TTL_SECS, ListingSpec, MAX_LISTING_TTL_SECS, MarketError, MarketFilter,
    MarketPage, NO_SUCH_ENTRY, NO_SUCH_LISTING, NO_SUCH_QUOTE, NO_SUCH_SOURCE, NO_SUCH_VENDOR,
    NOT_VENDORS_GOODS, PackLoad, RestockSpec, WantedSpec, account_instrument, budget_source,
    create_source, fund_from_faucet, halt_source, hidden_seller_orgs, is_hidden_org,
    is_public_listing, is_staff, list_goods, listing_lapsed, load_pack, may_list_vendor,
    may_view_listing, org_is_closed, org_may_trade, post_wanted, principal_account, refuse_market,
    register_vendor, restock_ask, retire_vendor, revise_wanted, shrink_ask, visible,
    withdraw_listing,
};
pub use boot::{HOLD_RECHECK_SWEEPS, RESERVE_GRACE_SWEEPS};
pub use boot::{
    MAX_BOOT_DELIVERY_PAGES, MAX_DRAWS_MIRRORED_PER_FIRE, MAX_LOT_RECONCILED_PER_FIRE,
    MAX_RECONCILED_QUOTES, MAX_SWEPT_PER_FIRE,
};
pub use facts::MarketFactProvider;
pub use ids::{
    ListingId, MAX_MARKET_ID_BYTES, MarketId, MarketSourceId, QuoteId, VendorId, parse_u64,
};
pub use lot::{
    ACTION_LOT, HoldStanding, LOT_REFUSED, LapsedHold, LotError, LotOp, MAX_DELIVER_ENTRIES,
    MAX_LOT_ENDPOINT_CHOICES, MAX_PAID_ENTRIES_PER_KIND, OUTCOME_ID as LOT_OUTCOME_ID,
    action_ref as lot_action_ref, draw_fact_id, hold_ttl_real_secs, is_listing_hold, lapsed_holds,
    lapsed_holds_where, listing_holder, listing_holder_text, listing_reservation,
    release_lapsed_hold,
};
pub use module::{
    AssetSale, AvailabilityProvider, CapacityPlan, CapacityProvider, CapacityReadError,
    CapacityRefusal, CatalogSource, DeliveryOrder, DeliveryProvider, DrawReceipts,
    MAX_CAPACITY_PLAN_BYTES, MAX_PROCEEDS_MEMO_BYTES, MAX_SALE_LINE_BYTES, MarketModule,
    MarketObserver, MarketWatch, Presence, PrivateSale, Proceeds, ProceedsPolicy, ProceedsRefusal,
    SWEEP_PERIOD_SECS, SWEEP_TAG, SaleTerms, SettledPurchase, SettledSale, VenueCut, VenueGate,
    VenueRefusal, asset_sale, draw_receipts, lot_supply, venue_gate,
};
pub use projection::{
    DEPTH_BUCKETS, DEPTH_QUANTITY_STEP, DepthBucket, PROJECTION_VISIT, PROJECTION_WINDOW_SECS,
    Projection, is_public_seller,
};
pub use record::{
    AvailabilityOutcome, AvailabilityRule, BID_ESCROW_KIND, CatalogEntry, DrawReceipt,
    FACT_LOT_DRAWN, Legality, Listing, LotCommodity, LotEndpoint, LotMatter,
    MAX_CATALOG_CODE_BYTES, MAX_CATALOG_ENTRIES, MAX_CATALOG_ENTRIES_PER_PACK,
    MAX_ENTRY_NAME_BYTES, MAX_ENTRY_TAGS, MAX_LISTINGS, MAX_LISTINGS_PER_SELLER,
    MAX_LISTINGS_PER_VENDOR, MAX_OPEN_QUOTES_PER_BUYER, MAX_PACK_BYTES, MAX_PROCEEDS_CUTS,
    MAX_PROCEEDS_LABEL_BYTES, MAX_QUANTITY, MAX_QUOTES, MAX_SOURCES, MAX_TRADE_ROWS, MAX_VENDORS,
    MarketSource, MarketVisibility, NO_VENDOR, ObservedRevisions, PaidKind, PaidLot, ProceedsCut,
    Quote, RecordError, Representation, Settlement, Supply, Vendor, VendorStatus, WithdrawnHold,
    check_entry, declared_hash,
};
// Doc 48 cut EX.4: the fee seam.
pub use fees::{VenueFeeAccounts, VenueFees};
pub use module::venue_fees;
// Doc 48 cut EX.5: services on the exchange.
pub use module::service_board;
pub use record::{MAX_SERVICES_SHOWN, Service, ServiceKind, ServiceSide, ServiceTerm};
pub use services::{ServiceBoard, board_to_read, service_lines, services_at};
// Doc 48 cut EX.8: the price history and the in-place reprice.
pub use api::reprice_listing;
pub use history::{
    FACTOR_CEILING, FACTOR_FLOOR, HISTORY_PERIODS, MAX_PRICE_SERIES, PERIOD_IC_SECS, PricePeriod,
    PriceSeries, PriceSide, SidePoint, latest_point, period_of, price_series, record_price,
};
// Doc 48 cut EX.2: the asset-state fact and a personal object listing's no-vault mark.
pub use record::{FACT_ASSET_STATE, NO_VAULT};
// Doc 48 cut EX.1a: the personal seller's API and its standing acceptance.
pub use seller::{
    ListingAcceptance, PersonalAsk, PersonalAssetAsk, PersonalBid, post_ask, post_asset, post_bid,
    withdraw_own,
};
pub use store::{
    MARKET_PAGE, MARKET_PAGE_MAX, MARKET_PAGE_VISIT, MAX_TRADES_PER_PAIR, META_KEY,
    MarketSettleStats, MarketStore, NS, SETTLE_LATENCY_BUCKETS_MS, catalog_key, listing_key, load,
    owner, quote_key, source_key, vendor_key, withdrawn_hold_key,
};
// Doc 48 cut EX.2: the one asset sale.
pub use trade::{
    AssetSaleTerms, asset_on_sale, asset_sale_spec, asset_state, asset_state_fact, live_title_sale,
    sells_title_of,
};
// Doc 48e (exchange G1): an exact lot sells whole.
pub use trade::{
    BID_LAPSED, BUY_NEEDS_APPROVAL, BUY_NOT_AGREED, BidSale, BidSaleRequest, BidTake, CANNOT_COVER,
    CAPACITY_UNREADABLE, DEAL_WINDOW_SECS, DELIVER_LANDED, DELIVER_TOO_LATE, DELIVER_UNCONFIRMED,
    DRAW_SETTLE_MARGIN_SECS, DRAW_TOO_LATE, DRAW_WINDOW_SECS, GRADED_BID, HOLD_ONLY_SOURCE,
    HOUSE_CANNOT_PAY, MANAGED_CORE_SALE, MAX_LAPSED_SWEEP_PER_CALL, MAX_OPEN_SALES_PER_BUYER,
    MAX_OPEN_SELLS_PER_VENDOR, NAME_SOURCE, NOT_AS_HELD, NOT_BUYING, NOT_SELLERS_GOODS,
    ONE_LOT_A_SALE, OVER_INTAKE, PORT_ONLY_ENDPOINT, QUOTE_TTL_LIVE, QUOTE_TTL_REMOTE,
    QuoteRequest, QuoteWindow, SALE_DISPUTE_REFUSED, SALES_SETTLING, SALES_STANDING, SELL_BUSY,
    SELL_HANDED_OVER, SELL_NEEDS_APPROVAL, SELL_NONE_HELD, SELL_NOT_AGREED, SELL_PREVIEW,
    SELL_PREVIEW_ALL, SELL_PREVIEW_NONE, SELL_QUEUE_FULL, SELL_REMEDY, SELL_SHORT, SELL_USAGE,
    SELLS_NOT_BUYS, SOLD_GENERIC, SOURCE_UNREADABLE, STALE_QUOTE, SaleDisputeGuard, UNFUNDED,
    UNSETTLEABLE, WANTED_IS_A_BID, accept, accept_at, accept_into, artefact_stamp,
    being_handed_over, best_bid, bid_take, bid_units, is_current, may_ask_again, may_quote,
    may_sell_all, quote, restage_deliver, restage_draw, sale_waits, sales_out_of, sell,
    sell_into_bid, terms_stand,
};
pub use trade::{WHOLE_LOT, sells_quantity};
// Doc 48e (exchange G2): whether a hold-backed listing's sale is in force.
pub use lot::sale_in_force;

pub mod mind_house;
pub mod mind_house_renewal;

#[cfg(test)]
mod help_figures;
