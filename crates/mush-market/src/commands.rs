//! The `+market` and `@market` surfaces (E6c, §5.3's grammar).
//!
//! Two primary verbs, both entered in the pinned rule-1 allowlist in the same commit
//! (08i §4, B11). Everything they do goes through [`crate::api`] and
//! [`crate::trade`], and every refusal goes through the existence-hiding renderer:
//! `No such listing.` / `No such quote.` / `No such vendor.`, identical for
//! nonexistent and unviewable, and a hidden vendor's **listings are absent** rather
//! than refused.
//!
//! `+market/depth` is the one read with no viewer in it at all: it renders
//! [`MarketStore::projection`](crate::MarketStore::projection), which takes no viewer
//! argument, so a staffer and a stranger get byte-identical output by construction.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{ArgShape, CmdError, CommandSpec, Ctx};
use mush_economy::{Amount, CatalogRef};
use smol_str::SmolStr;

use crate::api::{
    self, MarketError, MarketFilter, NO_SUCH_ENTRY, NO_SUCH_LISTING, NO_SUCH_QUOTE, NO_SUCH_VENDOR,
    may_view_listing, refuse_market,
};
use crate::ids::{ListingId, MarketId, MarketSourceId, QuoteId, VendorId, parse_u64};
use crate::record::{MarketVisibility, Supply};
use crate::store::{MARKET_PAGE, MarketStore};
use crate::trade::{QuoteRequest, QuoteWindow};

/// Register the two market verbs.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    // ---- E7r2: P1 — both verbs publish `Authoritative`, per group ----
    //
    // K8.5's rule is `classify_commands` **per group, before the first `reg.command`
    // of that group**, and this crate is the one the rule was written from: it failed
    // 140 tests at the K merge for want of it. Both verbs move
    // `LegacyPostImage -> Authoritative` by the **ceiling** rule a `CommandSpec` takes
    // over its switches (`@station`, `@inv`, `@wo`, `@prop`, `@domain`): `@market/vendor
    // stock` and `/withdraw` and `+market/accept` all stage
    // `Ctx::submit_authoritative` of the market-owned lot action. The other switches
    // read, or write the module's own `market:*` documents, and they ride the same
    // lane because a primary verb has one class.
    //
    // `LegacyPostImage` is **restored last**, so the class this module ends in is the
    // one its own documents ride — cut 9's campaign lane, exactly.
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: "+market".into(),
            shape: ArgShape::EqPair,
            switches: [
                "list", "show", "depth", "quote", "accept", "buy", "sell", "orders", "vendors",
                "post", "bid", "withdraw", "mine", "jobs", "history",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: "+market/history <catalog>:<code> [market=<venue>]\n\
                   \x20                                 the houses' ask and bid for a good at \
                   this venue, an IC week a row, for the last 24 IC weeks.\n\
                   +market/jobs [retrieval|passage|survey|crew|haul|escort] [market=<venue>]\n\
                   \x20                                 the jobs posted on this board: what \
                   each pays, any bond its taker escrows, when it is due, and the command \
                   that takes it.\n\
                   +market/list [legal=<class>|tag=<tag>|market=<venue>] [after=<id>]\n\
                   \x20                                 what is for sale, newest first, one \
                   bounded page at a time. A filter you may not use simply shows nothing. \
                   With no filter, where you stand in a port, you see that port's board. \
                   market= another port shows its daily bulletin: the best prices, how much is \
                   on offer at each, and how old they are.\n\
                   +market/show <listing>             one listing.\n\
                   +market/buy <good> <amount>        buy by name in one step: the cheapest \
                   seller here with that much quotes you the price and the total, and \
                   +market/buy go buys it (it takes up your newest open quote). For example: \
                   +market/buy reaction mass 12.\n\
                   +market/depth <catalog>:<code> [market=<venue>]\n\
                   \x20                                 the PUBLIC picture of a good, named by \
                   its catalog and code (a port good reads tacsim:<good>, as tacsim:metals): \
                   last trade, \
                   a price band, bucketed depth and the window's volume. It names no account, no \
                   listing, no counterparty and no seller's quantity, and it is the same for \
                   everyone who asks. Of another port it shows the daily bulletin.\n\
                   +market/quote <listing>[=<qty>] [remote]\n\
                   \x20                                 a price with a declared expiry. It \
                   reserves nothing: the goods are still anyone's until a deal is in force.\n\
                   +market/accept <quote>[=<endpoint>]\n\
                   \x20                                 take it up. You are the issuer: your \
                   escrow is placed from your own account, and the vendor accepts on its own \
                   standing. A listing sold out of an inventory endpoint is delivered INTO one, \
                   so name a vault you may draw from. You may write the endpoint as \
                   to=<vault>. Where the port knows your berthed hold, leave it off and the \
                   goods go there. Taking up a drawn quote whose goods have not moved yet \
                   asks for the hand-over again, and so does naming one of your own sales \
                   into a bid whose goods have not left yet. A quote on goods another player \
                   listed from their own stock is not asked for again: taking it up a second \
                   time answers that it has already been taken up.\n\
                   +market/sell <listing>\n\
                   \x20                                 what a house's standing bid still \
                   wants, what you hold where the sale would come from, and what selling all \
                   of it would take and pay. It sells nothing.\n\
                   +market/sell <listing>=<qty>|all [from=<vault>]\n\
                   \x20                                 sell into a house's standing bid out \
                   of your own endpoint (in a port, your berthed hold); all sells what the bid \
                   takes and leaves the rest. The house's payment is escrowed first and \
                   reaches you once the goods have moved into its stores; a refusal moves \
                   nothing.\n\
                   +market/sell <obj>=<vendor>        offer something you are carrying. The \
                   vendor escrows its payment first; you then accept the contract and \
                   deposit the goods into its vault (@vault/deposit). It buys CUSTODY, so \
                   your title record survives the sale.\n\
                   +market/orders                     your own open quotes and deals.\n\
                   +market/vendors                    who is trading.\n\
                   +market/post <lot> price=<n> [to=<player>] [market=<venue>] [days=<n>]\n\
                   \x20                                 list one exact lot you hold for sale, at \
                   a price per unit (split it to size first with @inv/split). The lot is held \
                   for the listing, and a buyer's purchase settles while you are away. With \
                   to=, it is a private offer: only that player sees it or may buy it.\n\
                   +market/post #<hull> price=<n> [to=<player>] [market=<venue>] [days=<n>]\n\
                   \x20                                 list a hull whose title you hold, at one \
                   price. Her hold must be empty and her core ungoverned; the bay will not \
                   strip, scrap or fit her while she is for sale; the sale settles only on the \
                   state the buyer was quoted, and her hold goes with her.\n\
                   +market/bid <ruleset>:<code> qty=<n> price=<n> into=<vault> [to=<player>] \
                   [market=<venue>] [days=<n>]\n\
                   \x20                                 post a bid. The whole price is held from \
                   your account at once and drawn as sellers fill it, while you are away; \
                   with to=, only that player may sell into it.\n\
                   +market/withdraw <listing>         take one of your own listings or bids \
                   down: the lot is yours to use again, and a bid's unspent hold comes back.\n\
                   +market/mine                       your own listings and bids. help exchange \
                   has the whole of it."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(market_cmd),
    )?;
    reg.command(
        CommandSpec {
            name: "@market".into(),
            shape: ArgShape::EqPair,
            switches: ["catalog", "vendor", "source"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: "@market/catalog load <pack>        load or reload a content pack. A bad entry \
                   fails the PACK and names it; the server keeps running.\n\
                   @market/catalog list [<pack>]      what is in the catalog.\n\
                   @market/catalog show <ruleset>:<code>\n\
                   @market/vendor create <org>=<vault> [name=<text>] [market=<venue>] [buy=<permille>]\n\
                   @market/vendor fund <vendor>=<amount> [faucet=<id>] [period=<secs>]\n\
                   \x20                                 the ONLY route by which value enters a \
                   vendor other than a sale: a registered faucet's drip under the [economy] mint \
                   cap.\n\
                   @market/vendor stock <vendor>=<ruleset>:<code> price=<n> [qty=<n>] \
                   [object=<obj>] [hidden] [days=<n>] [lead=<secs>]\n\
                   \x20                                 …or, for a lot-represented good, \
                   [endpoint=<vault>] [commodity=<id>] [grade=<n>] [lot=<lot>] — which RESERVES \
                   that much of the endpoint's stock until the listing sells or is withdrawn \
                   (with lot=, HOLDS that one lot, and the sale hands the lot itself over) — or, for a \
                   lot-represented good with no endpoint=, a listing DRAWN from the vendor's \
                   own storefront pool: its quantity is the counter, nothing is reserved, and \
                   the pool must hold at least that much. An organization's own officer may \
                   stock and withdraw its lot listings; everything else here is staff.\n\
                   @market/vendor withdraw <listing>  take a listing down and release anything it \
                   held.\n\
                   @market/vendor retire <vendor>     stop it trading. Live contracts still settle.\n\
                   @market/source create <org>=<vault> [market=<venue>] [spread=<permille>] \
                   [volume=<n>] [loss=<n>] [window=<secs>]\n\
                   @market/source budget <source>=[volume=<n>] [loss=<n>] [spread=<permille>]\n\
                   @market/source halt <source> [on|off]"
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(market_admin),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    Ok(())
}

pub(crate) fn info(ctx: &mut Ctx<'_>, msg: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "market", msg.into());
}

fn lines(ctx: &mut Ctx<'_>, v: Vec<String>) {
    for l in v {
        info(ctx, l);
    }
}

fn require_staff(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    if api::is_staff(ctx.w, ctx.actor) {
        Ok(())
    } else {
        Err(CmdError::msg("Permission denied."))
    }
}

/// Parse `<ruleset>:<code>` into a [`CatalogRef`] — the same grammar
/// `@asset/title … catalog=` takes (E6b).
pub(crate) fn parse_catalog(s: &str) -> Option<CatalogRef> {
    let (r, c) = s.trim().split_once(':')?;
    let (r, c) = (r.trim(), c.trim());
    if r.is_empty() || c.is_empty() {
        return None;
    }
    Some(CatalogRef {
        ruleset: SmolStr::new(r),
        code: SmolStr::new(c),
    })
}

/// The instrument this market trades in — derived from the vendor whose deal is
/// being priced, never configured here: `mush-market` is game-neutral and names no
/// currency of its own.
fn vendor_instrument(ctx: &Ctx<'_>, vendor: VendorId) -> Option<mush_economy::InstrumentId> {
    let account = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.vendor(vendor).map(|v| v.account))?;
    api::account_instrument(ctx, account)
}

// ---- +market ---------------------------------------------------------------

fn market_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("depth") {
        depth(ctx)
    } else if ctx.switches.has("show") {
        show(ctx)
    } else if ctx.switches.has("quote") {
        quote(ctx)
    } else if ctx.switches.has("accept") {
        accept(ctx)
    } else if ctx.switches.has("buy") {
        crate::buy::buy(ctx)
    } else if ctx.switches.has("sell") {
        sell(ctx)
    } else if ctx.switches.has("orders") {
        orders(ctx)
    } else if ctx.switches.has("vendors") {
        vendors(ctx)
    } else if ctx.switches.has("post") {
        post(ctx)
    } else if ctx.switches.has("bid") {
        bid(ctx)
    } else if ctx.switches.has("withdraw") {
        withdraw(ctx)
    } else if ctx.switches.has("mine") {
        mine(ctx)
    } else if ctx.switches.has("jobs") {
        crate::services::jobs(ctx)
    } else if ctx.switches.has("history") {
        crate::history::history(ctx)
    } else {
        list(ctx)
    }
}

/// An empty page whose live listings are all at other venues (Q-53-10).
pub const ELSEWHERE: &str = "Nothing is for sale here. Read another port's daily bulletin with \
     +market/list market=<venue>.";

/// One page of the market as the actor may read it from where they stand: what `+market/list`
/// and the economist's `market.list` both print.
pub(crate) struct BoardPage {
    /// What the page shows: another venue's remote view, then the listings.
    pub(crate) lines: Vec<String>,
    /// The listings on it.
    pub(crate) shown: Vec<crate::record::Listing>,
    /// Where the next page starts.
    pub(crate) next: Option<ListingId>,
}

/// One page of the live listings the actor may read from where they stand (Q-53-10,
/// [`api::visible_from`]): of a venue they read through its gate's remote view, only those they
/// deal in.
pub(crate) fn visible_here(
    ctx: &Ctx<'_>,
    filter: Option<&MarketFilter>,
    rows: usize,
    after: Option<ListingId>,
) -> api::MarketPage {
    let mut remote: std::collections::BTreeMap<MarketId, bool> = std::collections::BTreeMap::new();
    api::visible_from(ctx.w, ctx.actor, filter, rows, after, &mut |venue| {
        *remote
            .entry(venue.clone())
            .or_insert_with(|| remote_board(ctx, venue, None).is_some())
    })
}

/// Read one [`BoardPage`] of at most `rows` listings.
///
/// Doc 18 §4.3 (cut IC7): with no filter, a composition's presence gate names the venue of the
/// room the actor stands in, and the page is that venue's board. No gate, or a room in no venue,
/// is every board they may read.
///
/// Q-53-10: another venue's board is read through its gate's remote view, and of its live listings
/// a player sees only those they deal in ([`api::deals_in`]).
pub(crate) fn board_page(
    ctx: &Ctx<'_>,
    filter: Option<MarketFilter>,
    rows: usize,
    after: Option<ListingId>,
) -> BoardPage {
    let filter = filter.or_else(|| gate_venue(ctx).map(MarketFilter::Market));
    let mut lines: Vec<String> = match &filter {
        Some(MarketFilter::Market(venue)) if after.is_none() => {
            remote_board(ctx, venue, None).unwrap_or_default()
        }
        _ => Vec::new(),
    };
    let page = visible_here(ctx, filter.as_ref(), rows, after);
    let shown: Vec<crate::record::Listing> = ctx
        .w
        .module_state::<MarketStore>()
        .map(|s| {
            let listed = page.ids.iter().filter_map(|id| s.listing(*id));
            listed.cloned().collect()
        })
        .unwrap_or_default();
    lines.extend(shown.iter().map(|l| listing_line(ctx, l)));
    if lines.is_empty() {
        let nothing = if page.next.is_some() {
            "Nothing on this page is for sale."
        } else if page.withheld {
            ELSEWHERE
        } else {
            "Nothing is for sale."
        };
        lines.push(nothing.to_string());
    }
    BoardPage {
        lines,
        shown,
        next: page.next,
    }
}

fn list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // The whole argument, not `lhs()`: this verb's grammar is `key=value` words and
    // `ArgShape::EqPair` splits on the first `=`, so `legal=restricted` would arrive
    // as lhs "legal" and rhs "restricted" and match nothing.
    let arg = ctx.args.raw().trim().to_string();
    let mut filter: Option<MarketFilter> = None;
    let mut narrowed = String::new();
    let mut after: Option<ListingId> = None;
    for word in arg.split_whitespace() {
        if let Some(rest) = word.strip_prefix("after=") {
            after = parse_u64(rest).map(ListingId);
        } else {
            // An unknown filter word parses to `MarketFilter::Nothing`, which matches
            // nothing — an EMPTY LIST, never a refusal (08a decision 13).
            filter = Some(MarketFilter::parse(word));
            narrowed = format!(" {word}");
        }
    }
    let page = board_page(ctx, filter, MARKET_PAGE, after);
    let mut out = page.lines;
    // **The cursor is unconditional on the walk, never on the match** (independent
    // verify fold, D3). `api::visible` is correctly bounded on records *visited* and
    // returns the last record visited, so the API pages in step for every viewer — but
    // the render only printed the cursor in the `else` after the empty case, so a viewer
    // whose 256 newest live listings were all unviewable got "Nothing is for sale." with
    // the cursor **discarded** and every older public listing unreachable from the
    // player surface. Five vendors at `MAX_LISTINGS_PER_VENDOR` build that wall, so
    // hidden state denied public state.
    if let Some(next) = page.next {
        out.push(format!("(more: +market/list after={next}{narrowed})"));
    }
    // The 2026-11-24 playtest: the page ends saying how to buy, with its own numbers.
    out.extend(crate::buy::list_footer(ctx, &page.shown));
    lines(ctx, out);
    Ok(())
}

// ---- doc 18 cut IC0: the one money render ------------------------------------

/// **The one money render in the market** (doc 18 cut IC0). Every price, total, band,
/// volume and baseline a market verb or the economist prints goes through here, so a
/// 700-centicredit price reads in the instrument's own scale and symbol and never as
/// the bare minor value the verbs used to print. It is [`mush_economy::render_amount`]
/// — the economy's one player-facing render — on the instrument the record settles
/// in; the bare minor value is kept only for an amount nothing knows the instrument
/// of, because a render never refuses. The parse side (`price=<n>`) still takes minor
/// units, exactly as every economy verb does.
#[must_use]
pub(crate) fn money(
    w: &mush_core::World,
    instrument: Option<&mush_economy::InstrumentId>,
    amount: Amount,
) -> String {
    match (w.module_state::<mush_economy::EconomyStore>(), instrument) {
        (Some(economy), Some(instrument)) => {
            mush_economy::render_amount(economy.snapshot(), instrument, amount)
        }
        _ => amount.to_decimal_string(0),
    }
}

/// The instrument a vendor's deals settle in: its own cash account's.
#[must_use]
pub(crate) fn vendor_instrument_of(
    w: &mush_core::World,
    vendor: VendorId,
) -> Option<mush_economy::InstrumentId> {
    let account = w.module_state::<MarketStore>()?.vendor(vendor)?.account;
    w.module_state::<mush_economy::EconomyStore>()?
        .snapshot()
        .account(account)
        .map(|a| a.instrument.clone())
}

/// The instrument a listing settles in: its vendor's, or a personal listing's own
/// account's (doc 48 cut EX.1a).
#[must_use]
pub(crate) fn listing_instrument(
    w: &mush_core::World,
    l: &crate::record::Listing,
) -> Option<mush_economy::InstrumentId> {
    match l.account {
        Some(account) => w
            .module_state::<mush_economy::EconomyStore>()?
            .snapshot()
            .account(account)
            .map(|a| a.instrument.clone()),
        None => vendor_instrument_of(w, l.vendor),
    }
}

/// The instrument a quote settles in: its listing's while the listing stands, and the
/// seller's vendor record's once it is gone — a lot listing is deleted by its one
/// sale, and a settled quote is the tape row that must describe itself afterwards.
#[must_use]
pub(crate) fn quote_instrument(
    w: &mush_core::World,
    q: &crate::record::Quote,
) -> Option<mush_economy::InstrumentId> {
    let store = w.module_state::<MarketStore>()?;
    // Doc 48 cut EX.1a: a personal listing's own account names its instrument, and a
    // sold one (an exact lot's listing goes with its sale) the venue's.
    if let Some(listing) = store.listing(q.listing) {
        return listing_instrument(w, listing);
    }
    let vendor = match &q.seller {
        mush_org::PrincipalId::Organization(org) => store.vendor_of_org(*org).map(|v| v.id),
        mush_org::PrincipalId::Object(_) | mush_org::PrincipalId::System(_) => None,
    };
    match vendor {
        Some(vendor) => vendor_instrument_of(w, vendor),
        None => market_instrument(w, &q.market),
    }
}

/// The instrument a venue trades in: that of its first vendor by id. One instrument
/// per venue is the market's working assumption (a listing settles in its vendor's,
/// and the projection sums prices across vendors as if they agreed); a venue with no
/// vendor renders bare minor.
#[must_use]
pub(crate) fn market_instrument(
    w: &mush_core::World,
    market: &MarketId,
) -> Option<mush_economy::InstrumentId> {
    let vendor = w
        .module_state::<MarketStore>()?
        .vendors()
        .find(|v| &v.market == market)?
        .id;
    vendor_instrument_of(w, vendor)
}

/// The instrument a catalogue **baseline** is read in: the first vendor's by id, there
/// being no venue in a catalogue entry. A reference price in a world with no vendor
/// renders bare minor.
#[must_use]
pub(crate) fn catalog_instrument(w: &mush_core::World) -> Option<mush_economy::InstrumentId> {
    let vendor = w.module_state::<MarketStore>()?.vendors().next()?.id;
    vendor_instrument_of(w, vendor)
}

/// Read-only summary of a market listing's effective post-spread execution
/// price, currency instrument, seller/shop display name, and funding state.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ListingSummary {
    /// Post-spread unit execution price (`trade::price_for`).
    pub price: mush_economy::Amount,
    /// Display instrument (`listing_instrument`), if resolvable.
    pub instrument: Option<mush_economy::InstrumentId>,
    /// Vendor or personal seller display name (`seller::seller_name`).
    pub seller_name: String,
    /// For standing bids (`l.source.is_wanted()`), whether the bid can currently
    /// fund at least one unit (`true` for asks with `l.quantity > 0`).
    pub funded: bool,
}

/// Summarize `l`'s effective post-spread price, instrument, seller name, and
/// bid funding state using the exact rules of `+market/list`.
#[must_use]
pub fn summarize_listing(w: &mush_core::World, l: &crate::record::Listing) -> ListingSummary {
    let store = w.module_state::<MarketStore>();
    let seller_name = crate::seller::seller_name(w, l);
    let price = crate::trade::price_for(l, store);
    let instrument = listing_instrument(w, l);
    let funded = if l.source.is_wanted() {
        let personal = l.is_personal() && crate::seller::bid_funds(w, l, 1);
        let vendor_funded = store
            .and_then(|s| s.vendor(l.vendor))
            .and_then(|v| {
                w.module_state::<mush_economy::EconomyStore>()?
                    .snapshot()
                    .account(v.account)
                    .map(|a| {
                        a.posted_balance
                            .minor()
                            .saturating_sub(a.held_amount.minor())
                    })
            })
            .is_some_and(|available| available >= price.minor());
        (personal || vendor_funded) && l.quantity > 0
    } else {
        l.quantity > 0
    };
    ListingSummary {
        price,
        instrument,
        seller_name,
        funded,
    }
}

pub(crate) fn listing_line(ctx: &Ctx<'_>, l: &crate::record::Listing) -> String {
    let name = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&l.catalog).map(|e| e.name.to_string()))
        .unwrap_or_else(|| l.catalog.code.to_string());
    // Doc 48 cut EX.1a: a personal listing names its seller.
    let shop = crate::seller::seller_name(ctx.w, l);
    // **The row advertises the price the deal executes at** (independent verify fold,
    // D4): a maker's spread moved `Quote.price`, and this line read `Listing.price`
    // unmoved, so `+market/list` advertised a price nobody pays.
    let price = crate::trade::price_for(l, ctx.w.module_state::<MarketStore>());
    let instrument = listing_instrument(ctx.w, l);
    // Doc 18 cut IC8: a standing bid is demand, rendered as such, with " — not buying"
    // when the bidder's own account cannot fund one unit (or cannot be read).
    if l.source.is_wanted() {
        // Doc 48 cut EX.1a: a personal bid is funded while its own escrow covers a unit.
        let personal = l.is_personal() && crate::seller::bid_funds(ctx.w, l, 1);
        let funded = personal
            || ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.vendor(l.vendor))
                .and_then(|v| {
                    ctx.w
                        .module_state::<mush_economy::EconomyStore>()?
                        .snapshot()
                        .account(v.account)
                        .map(|a| {
                            a.posted_balance
                                .minor()
                                .saturating_sub(a.held_amount.minor())
                        })
                })
                .is_some_and(|available| available >= price.minor());
        // Doc 18 cut IC10: an exhausted bid stands at quantity 0 and is not buying.
        let funded = funded && l.quantity > 0;
        return format!(
            "#{} {name} — wanted {} × {} [{}] by {shop}{}",
            l.id,
            l.quantity,
            money(ctx.w, instrument.as_ref(), price),
            l.market,
            if funded { "" } else { " — not buying" }
        );
    }
    format!(
        "#{} {name} — {} × {} [{}]{}{}",
        l.id,
        l.quantity,
        money(ctx.w, instrument.as_ref(), price),
        l.market,
        if shop.is_empty() {
            String::new()
        } else {
            format!(" at {shop}")
        },
        match (l.visibility, l.private_to.is_some()) {
            (MarketVisibility::Public, _) => "",
            (MarketVisibility::Hidden, true) => crate::seller::PRIVATE_MARK,
            (MarketVisibility::Hidden, false) => " (hidden)",
        }
    )
}

fn show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let Some(id) = parse_u64(ctx.args.lhs()).map(ListingId) else {
        return Err(refuse(ctx, NO_SUCH_LISTING));
    };
    let Some(l) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(id).cloned())
    else {
        return Err(refuse(ctx, NO_SUCH_LISTING));
    };
    // Identical text for nonexistent and unviewable — the whole of 08a decision 13.
    if !may_view_listing(ctx.w, ctx.actor, &l) {
        return Err(refuse(ctx, NO_SUCH_LISTING));
    }
    // Q-53-10: from elsewhere, the gate's remote view of that good, unless they deal in it.
    if !api::deals_in(ctx.w, ctx.actor, &l)
        && let Some(board) = remote_board(ctx, &l.market, Some(&l.catalog))
    {
        lines(ctx, board);
        return Ok(());
    }
    let line = listing_line(ctx, &l);
    let extra = match &l.source {
        Supply::Stock { .. } => "in stock".to_string(),
        Supply::Market { .. } => "quoted by a market maker".to_string(),
        Supply::Procurement { lead } => format!("procured, delivered by {}", lead.at),
        // E7r2 P1: the handles are OPAQUE. A viewer learns that the stock is real and
        // already held — which is the honest thing a reserving listing says — and
        // learns no endpoint, no commodity id and no other principal's inventory.
        Supply::Lot { .. } => "held stock, reserved for this listing".to_string(),
        // Doc 48 cut EX.1a: a personal bid is escrowed, and its bidder buys.
        Supply::Wanted { .. } if l.is_personal() => crate::seller::BID_SUPPLY.to_string(),
        // Doc 18 cut IC8: a standing bid — opaque like the lot handles.
        Supply::Wanted { .. } => "a standing bid; the house buys this".to_string(),
    };
    lines(ctx, vec![line, format!("  supply: {extra}")]);
    Ok(())
}

/// `+market/depth <ruleset>:<code> [market=<venue>]` — **the gate's own render**.
///
/// The projection function has no viewer parameter, so the live book of a venue is the same
/// for everyone who reads it. Who may read it live differs: at another port a player gets the
/// daily bulletin's row (Q-53-10), and staff get the live book.
///
/// When no `market=` word names a venue (or the word does not parse, which has always counted
/// as none), the asker's room decides, if a composition's presence gate names that room's venue
/// (doc 18 §4.3, cut IC7).
fn depth(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // The whole argument (see `list`): `market=<venue>` carries its own `=`.
    let arg = ctx.args.raw().trim().to_string();
    let mut words = arg.split_whitespace();
    let Some(catalog) = words.next().and_then(parse_catalog) else {
        return Err(refuse(ctx, NO_SUCH_ENTRY));
    };
    let mut market: Option<MarketId> = None;
    for w in words {
        if let Some(rest) = w.strip_prefix("market=") {
            market = MarketId::new(rest);
        }
    }
    let hidden = api::hidden_seller_orgs(ctx);
    // Doc 18 §4.3 (cut IC7): with no `market=` word, the venue of the room the actor
    // stands in comes first, when a composition's presence gate names one — the same
    // answer for everyone in that room, so the projection stays viewer-free.
    let market = market.or_else(|| gate_venue(ctx));
    // With no venue named, the venue of the first **public** listing or trade of that
    // good — and, when there is none, a fixed fallback rather than a different
    // message. Both halves matter. Reading every listing here would have made the
    // default an existence oracle for a hidden one (it would pick that listing's
    // venue), and answering "nothing trades in that" for the empty case would have
    // made the *shape* of the reply one, because a good with only hidden listings
    // would have rendered an empty projection where a good with none rendered a
    // sentence. Both now render the empty projection, byte for byte.
    let market = market
        .or_else(|| default_market(ctx, &catalog, &hidden))
        .or_else(|| MarketId::new("default"));
    let Some(market) = market else {
        return Err(refuse(ctx, NO_SUCH_ENTRY));
    };
    let head = format!("{}:{} in {market}", catalog.ruleset, catalog.code);
    // Q-53-10: from elsewhere, the gate's remote view of that good.
    // The head line comes first in both, so a client drops the last venue's book.
    if let Some(board) = remote_board(ctx, &market, Some(&catalog)) {
        lines(ctx, [vec![head], board].concat());
        return Ok(());
    }
    let now = ctx.w.now();
    // **No deep copy of the whole economy on a player verb** (independent verify fold,
    // D5). This held the only whole-snapshot clone in the tree, and `EconomySnapshot` is
    // some twenty owned maps — instruments, accounts and their indexes, idempotency,
    // assets, vaults, approvals, holds, cadences, obligations, contracts — with no `Arc`
    // and no copy-on-write, so `+market/depth` copied the whole world's economy on every
    // call by any player, on the single-writer world task, with no rate limit: 200 calls
    // went 2.8 ms → 31.3 ms after 300 extra *accounts*, with the market state unchanged.
    // The clone bought nothing either: both module states are shared reborrows of the
    // same `&World`, so they can simply be held at once.
    let economy = ctx.w.module_state::<mush_economy::EconomyStore>();
    let store = ctx.w.module_state::<MarketStore>();
    let (Some(economy), Some(store)) = (economy, store) else {
        return Err(refuse(ctx, NO_SUCH_ENTRY));
    };
    let p = store.projection(&catalog, &market, economy.snapshot(), &hidden, now);
    let instrument = market_instrument(ctx.w, &market);
    let render = |amount: Amount| money(ctx.w, instrument.as_ref(), amount);
    let mut out = vec![
        head,
        format!(
            "  last trade: {}   band: {}..{}   volume ({} d): {}",
            p.last_trade.map_or("—".to_string(), render),
            render(p.band.0),
            render(p.band.1),
            p.window_secs / 86_400,
            render(p.volume)
        ),
    ];
    let depth: Vec<String> = p
        .depth
        .iter()
        .filter(|b| b.quantity > 0)
        .map(|b| format!("{}×{}", render(b.price), b.quantity))
        .collect();
    out.push(format!(
        "  depth: {}",
        if depth.is_empty() {
            "—".to_string()
        } else {
            depth.join("  ")
        }
    ));
    lines(ctx, out);
    Ok(())
}

/// The venue a good trades in, when the caller named none.
///
/// Reads **exactly** the set the projection itself folds, through the projection's own
/// two predicates — never the viewer, and never a record the projection would have
/// ignored. A hidden listing must not be able to choose the venue any more than it can
/// move a number in it.
///
/// Two independent fixes (independent verify fold, D7 and D8):
///
/// - it applied two of the projection's four listing tests, so a **lapsed** public
///   listing still chose the header venue while contributing nothing to the numbers,
///   and a good whose only public listing had lapsed rendered a different first line
///   from a good with no listing at all. It calls `MarketStore::publishes` now, so the
///   two cannot drift again;
/// - it walked `store.listings` and then `store.quotes` — the **whole maps**, up to
///   1 024 + 2 048 records per call — rather than the pair index the projection uses.
///   Both walks are `range` scans scoped to the one catalogue now.
fn default_market(
    ctx: &Ctx<'_>,
    catalog: &CatalogRef,
    hidden: &[mush_org::OrgId],
) -> Option<MarketId> {
    let store = ctx.w.module_state::<MarketStore>()?;
    let now = ctx.w.now();
    let venues: Vec<MarketId> = store.markets_of_catalog(catalog).cloned().collect();
    for market in venues {
        if store
            .listings_for(catalog, &market)
            .any(|l| store.publishes(l, hidden, now))
        {
            return Some(market);
        }
    }
    let traded: Vec<MarketId> = store.markets_of_trades(catalog).cloned().collect();
    traded.into_iter().find(|market| {
        store
            .trades_for(catalog, market)
            .any(|q| store.publishes_trade(q, hidden))
    })
}

/// The venue of the room the actor stands in, when a composition's presence gate names
/// one (doc 18 §4.3 `venue_of_room`, cut IC7) — the `market=` default.
pub(crate) fn gate_venue(ctx: &Ctx<'_>) -> Option<MarketId> {
    let gate = crate::module::venue_gate(ctx.w)?;
    let room = ctx.w.get(ctx.actor).and_then(|o| o.location)?;
    gate.venue_of_room(ctx.w, room)
}

/// What the actor reads of `venue` from where they stand ([`VenueGate::remote_board`]); `None`
/// where they read the live board: at that venue, wherever the gate has no remote view, and
/// everywhere for staff.
///
/// [`VenueGate::remote_board`]: crate::module::VenueGate::remote_board
fn remote_board(ctx: &Ctx<'_>, venue: &MarketId, good: Option<&CatalogRef>) -> Option<Vec<String>> {
    if gate_venue(ctx).as_ref() == Some(venue) || api::is_staff(ctx.w, ctx.actor) {
        return None;
    }
    crate::module::venue_gate(ctx.w)?.remote_board(ctx.w, venue, good)
}

fn quote(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_string();
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_string();
    let mut words = lhs.split_whitespace();
    let Some(listing) = words.next().and_then(parse_u64).map(ListingId) else {
        return Err(refuse(ctx, NO_SUCH_LISTING));
    };
    let remote = lhs.contains("remote") || rhs.contains("remote");
    // Doc 48e (exchange G1): an omitted quantity is one unit, or an exact lot's whole quantity
    // (it sells whole).
    let whole = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(listing))
        .filter(|l| l.source.exact_lot().is_some())
        .map(|l| l.quantity);
    let quantity = rhs
        .split_whitespace()
        .next()
        .and_then(|s| s.parse::<u64>().ok())
        .or(whole)
        .unwrap_or(1);
    let req = QuoteRequest {
        listing,
        quantity,
        window: if remote {
            QuoteWindow::Remote
        } else {
            QuoteWindow::Live
        },
        ttl_live: crate::trade::QUOTE_TTL_LIVE,
        ttl_remote: crate::trade::QUOTE_TTL_REMOTE,
        presence: crate::module::Presence::Here,
    };
    match crate::trade::quote(ctx, &req) {
        Ok(id) => {
            let q = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.quote(id).cloned());
            let msg = q.map_or_else(
                || format!("Quote #{id}."),
                |q| {
                    let instrument = quote_instrument(ctx.w, &q);
                    let mut line = format!(
                        "Quote #{id}: {} × {} = {} — good until {} (real time). It reserves \
                         nothing; take it up with +market/accept #{id}.",
                        q.quantity,
                        money(ctx.w, instrument.as_ref(), q.price),
                        money(ctx.w, instrument.as_ref(), q.total()),
                        q.expires.at
                    );
                    line.push_str(&venue_cut_lines(ctx, &q, instrument.as_ref()));
                    line
                },
            );
            let actor = ctx.actor;
            let take = format!("+market/accept #{id}");
            ctx.out.offer_to_actor(actor, "market", &msg, &[take]);
            Ok(())
        }
        Err(e) => Err(crate::buy::refuse_with_way(ctx, &e, Some(listing))),
    }
}

/// **The venue's cuts on a quote** (doc 50b item 5; Q-50-59): each cut the venue's law takes out
/// of the seller's proceeds ([`crate::module::ProceedsPolicy::venue_cuts`]), with its reason, on
/// a lot ask (a bid is sold into, never quoted; a house's sale line names its cuts). Empty when
/// the venue takes none.
pub(crate) fn venue_cut_lines(
    ctx: &Ctx<'_>,
    q: &crate::record::Quote,
    instrument: Option<&mush_economy::InstrumentId>,
) -> String {
    let Some(listing) = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(q.listing))
    else {
        return String::new();
    };
    let Supply::Lot { commodity, .. } = &listing.source else {
        return String::new();
    };
    let Some(policy) = crate::module::proceeds_policy(ctx.w) else {
        return String::new();
    };
    policy
        .venue_cuts(ctx.w, &listing.market, &commodity.0, q.quantity, q.total())
        .into_iter()
        .map(|cut| {
            format!(
                " Out of it the seller pays {} {} ({}).",
                cut.label,
                money(ctx.w, instrument, cut.amount),
                cut.reason
            )
        })
        .collect()
}

fn accept(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // Doc 18 cut IC7 (L6, F12): the quote id is the first word of the left-hand side; a
    // second word, if any, must be `to` (any case), and then the right-hand side is the
    // destination. So `+market/accept <quote>=<vault>` (E7r2's spelling) and
    // `+market/accept <quote> to=<vault>` (doc 18's) are one command; anything else is
    // no such quote.
    let lhs = ctx.args.lhs().trim().to_string();
    let mut words = lhs.split_whitespace();
    let Some(id) = words.next().and_then(parse_u64).map(QuoteId) else {
        return Err(no_such_quote(ctx));
    };
    let second = words.next();
    if words.next().is_some() || second.is_some_and(|w| !w.eq_ignore_ascii_case("to")) {
        return Err(no_such_quote(ctx));
    }
    // ---- doc 18 cut IC7: a taken-up Draw whose goods have not moved ----
    //
    // Asking again re-stages the same paid leg under its contract key (D-18-32); it is
    // the same request to the driver, so it moves nothing twice. Anything that is not a
    // re-stageable Draw falls through to the accept and its existing answers. The
    // success line is worded so a back-pressure line in the same step does not
    // contradict it.
    match crate::trade::restage_draw(ctx, id) {
        Ok(Some(contract)) => {
            info(
                ctx,
                format!(
                    "Asking again for the hand-over on contract #{contract}. It settles once \
                     the goods have moved."
                ),
            );
            return Ok(());
        }
        Err(e) => return Err(refuse_market(ctx, &e)),
        Ok(None) => {}
    }
    // ---- doc 18 cut IC10: one of your own sales into a bid, not yet handed over ----
    //
    // The same remedy for the seller's leg (`restage_deliver`): the same contract key
    // and byte-identical parameters, so it moves nothing twice; the same line.
    match crate::trade::restage_deliver(ctx, id) {
        Ok(Some(contract)) => {
            info(
                ctx,
                format!(
                    "Asking again for the hand-over on contract #{contract}. It settles once \
                     the goods have moved."
                ),
            );
            return Ok(());
        }
        Err(e) => return Err(refuse_market(ctx, &e)),
        Ok(None) => {}
    }
    // E7r2 P1: `+market/accept <quote>=<vault>` names where a lot-represented purchase
    // is delivered. Every E6c representation ignores it, and a lot purchase that names
    // none — and that no presence gate can place — is refused **before any money
    // moves**.
    let destination = ctx
        .args
        .rhs()
        .and_then(|rhs| rhs.split_whitespace().next().and_then(parse_u64))
        .map(|id| mush_inventory::EndpointRef(mush_economy::VaultId(id)));
    take_up(ctx, id, destination)
}

/// `No such quote.`, with the way to get one ([`crate::buy::QUOTE_HINT`]), counted as the
/// existence-hiding refusal it is.
fn no_such_quote(ctx: &mut Ctx<'_>) -> CmdError {
    crate::buy::refuse_with_way(ctx, &MarketError::NoStanding(NO_SUCH_QUOTE), None)
}

/// **Take up quote `id`** (`+market/accept`'s accept, and `+market/buy go`'s): the accept, its
/// signatory clause, and the refusal with its way forward.
pub(crate) fn take_up(
    ctx: &mut Ctx<'_>,
    id: QuoteId,
    destination: Option<mush_inventory::EndpointRef>,
) -> Result<(), CmdError> {
    let listing = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.quote(id).map(|q| q.listing));
    // Doc 18 cut IC14 row 52 (§4.3; Q-18-47): who signs for the seller, read before
    // the accept (the listing may be drawn down by it); the venue gate names them,
    // and a gate that does not leaves the line as it was.
    let signs = accept_signatory(ctx, id);
    match crate::trade::accept_at(ctx, id, destination, crate::module::Presence::Here) {
        Ok(contract) => {
            let signs = signs
                .map(|(signatory, shop)| {
                    ACCEPT_SIGNS
                        .replace("{signatory}", &signatory)
                        .replace("{shop}", &shop)
                })
                .unwrap_or_default();
            info(
                ctx,
                format!(
                    "Agreed. Contract #{contract} carries it; your payment is escrowed and \
                     settles when the terms are met.{signs}"
                ),
            );
            Ok(())
        }
        Err(e) => Err(crate::buy::refuse_with_way(ctx, &e, listing)),
    }
}

/// **The accept line's signatory clause** (doc 18 cut IC14 row 52; §4.3; Q-18-47),
/// appended to `+market/accept`'s success line when the venue gate names who signs
/// for the seller: `{signatory}` that person's name, `{shop}` the vendor's name.
pub const ACCEPT_SIGNS: &str = " {signatory} signs for {shop}.";

/// Who signs for quote `id`'s seller, and the vendor's name, when the composed venue
/// gate names a signatory (doc 18 cut IC14 row 52). `None` for an unknown quote, a
/// listing or vendor no longer on the books, no gate, or a gate that names nobody.
fn accept_signatory(ctx: &Ctx<'_>, id: QuoteId) -> Option<(String, String)> {
    let store = ctx.w.module_state::<MarketStore>()?;
    let quote = store.quote(id)?;
    let listing = store.listing(quote.listing)?;
    let shop = store.vendor(listing.vendor)?.name.to_string();
    let signatory =
        crate::module::venue_gate(ctx.w)?.signatory(ctx.w, &quote.market, &quote.seller)?;
    Some((signatory, shop))
}

/// How much the lot arm sells (doc 18 cut IC10; doc 20 cut SM.5 adds `all`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum SellQty {
    /// Exactly this many.
    Exact(u64),
    /// What the bid takes: `min(remaining, held, house units, room)` ([`crate::BidTake::take`]).
    All,
}

/// The lot arm's parsed arguments (doc 18 cut IC10; doc 20 cut SM.5).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum LotSell {
    /// `+market/sell <listing>` with no `=`: the read-only preview of what the bid takes.
    Preview(ListingId),
    /// `+market/sell <listing>=<qty>|all [from=<vault>]`: a sale into the bid.
    Sell(ListingId, SellQty, Option<mush_inventory::EndpointRef>),
}

/// **The lot arm's grammar** (doc 18 cut IC10; doc 18 §6 writes it bare, `+market/sell
/// 21=20`): the left side is bare ASCII digits naming a listing the actor may view.
/// `None` when the left side is not that — every `#`-prefixed left side stays a dbref
/// for the object arm, and a bare number naming no viewable listing reads exactly as an
/// unknown object does (existence hiding). Then (doc 20 cut SM.5, §7.2): **no `=` at
/// all is the preview** (it takes no source: `from=` lives on the right side, so the
/// preview reads the source the sale would default to); otherwise the right side's first
/// word is a quantity or `all`, and an optional second word `from=<vault>` (digits,
/// optional `#`). `Some(Err(..))` is the lot arm's own refusal: an empty or malformed
/// right side (since SM.5 the lot arm owns it, the left side having named a viewable
/// listing), or an ask rather than a bid — on the bare form checked before the preview,
/// on the `=` forms after the right side parses (the IC10 order).
fn lot_sell_args(ctx: &Ctx<'_>) -> Option<Result<LotSell, &'static str>> {
    let lhs = ctx.args.lhs().trim();
    if lhs.is_empty() || !lhs.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let id = ListingId(lhs.parse::<u64>().ok()?);
    let listing = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(id).cloned())
        .filter(|l| api::may_view_listing(ctx.w, ctx.actor, l))?;
    let Some(rhs) = ctx.args.rhs() else {
        if !listing.source.is_wanted() {
            return Some(Err(crate::trade::SELLS_NOT_BUYS));
        }
        return Some(Ok(LotSell::Preview(id)));
    };
    let mut words = rhs.split_whitespace();
    let quantity = match words.next() {
        Some(word) if word.eq_ignore_ascii_case("all") => SellQty::All,
        Some(word) => match word.parse::<u64>() {
            Ok(quantity) => SellQty::Exact(quantity),
            Err(_) => return Some(Err(crate::trade::SELL_USAGE)),
        },
        None => return Some(Err(crate::trade::SELL_USAGE)),
    };
    let source = match words.next() {
        None => None,
        Some(word) => {
            let vault = word
                .strip_prefix("from=")
                .map(|v| v.strip_prefix('#').unwrap_or(v))
                .filter(|v| !v.is_empty() && v.bytes().all(|b| b.is_ascii_digit()))
                .and_then(|v| v.parse::<u64>().ok());
            match vault {
                Some(v) => Some(mush_inventory::EndpointRef(mush_economy::VaultId(v))),
                None => return Some(Err(crate::trade::SELL_USAGE)),
            }
        }
    };
    if words.next().is_some() {
        return Some(Err(crate::trade::SELL_USAGE));
    }
    if !listing.source.is_wanted() {
        return Some(Err(crate::trade::SELLS_NOT_BUYS));
    }
    Some(Ok(LotSell::Sell(id, quantity, source)))
}

/// **The bare preview** (doc 20 cut SM.5, §7.2): what the bid still wants, what the
/// seller holds at the source a sale would default to, and what `=all` would sell. A
/// pure read through [`crate::trade::bid_take`], so it never says more than a sale would.
fn sell_preview(ctx: &mut Ctx<'_>, listing: ListingId) -> Result<(), CmdError> {
    let take = match crate::trade::bid_take(ctx, listing, None, crate::module::Presence::Here) {
        Ok(take) => take,
        Err(e) => return Err(refuse_market(ctx, &e)),
    };
    let instrument = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(listing).cloned())
        .and_then(|l| listing_instrument(ctx.w, &l));
    let price = money(ctx.w, instrument.as_ref(), take.price);
    let id = listing.0.to_string();
    info(
        ctx,
        crate::trade::SELL_PREVIEW
            .replace("{listing}", &id)
            .replace("{name}", &take.name)
            .replace("{house}", &take.house)
            .replace("{remaining}", &take.remaining.to_string())
            .replace("{price}", &price)
            .replace("{held}", &take.held.to_string()),
    );
    let units = take.take();
    let gross = i64::try_from(units)
        .ok()
        .and_then(|q| take.price.minor().checked_mul(q))
        .map(Amount::from_minor);
    let line = match gross {
        Some(gross) if units > 0 => crate::trade::SELL_PREVIEW_ALL
            .replace("{listing}", &id)
            .replace("{take}", &units.to_string())
            .replace("{gross}", &money(ctx.w, instrument.as_ref(), gross)),
        _ => crate::trade::SELL_PREVIEW_NONE.replace("{listing}", &id),
    };
    info(ctx, line);
    Ok(())
}

fn sell(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // ---- doc 18 cut IC10: the lot arm — a sale into a standing bid ----
    match lot_sell_args(ctx) {
        Some(Ok(LotSell::Preview(listing))) => return sell_preview(ctx, listing),
        Some(Ok(LotSell::Sell(listing, quantity, source))) => {
            // Doc 20 cut SM.5: `all` sells what the bid takes now, read through the
            // same steps as the preview; nothing to take is refused with the reason.
            let quantity = match quantity {
                SellQty::Exact(quantity) => quantity,
                SellQty::All => {
                    let take = match crate::trade::bid_take(
                        ctx,
                        listing,
                        source,
                        crate::module::Presence::Here,
                    ) {
                        Ok(take) => take,
                        Err(e) => return Err(refuse_market(ctx, &e)),
                    };
                    let units = take.take();
                    if units == 0 {
                        let why = if take.remaining == 0 {
                            crate::trade::NOT_BUYING
                        } else if take.house_units == 0 {
                            crate::trade::UNFUNDED
                        } else {
                            crate::trade::SELL_NONE_HELD
                        };
                        return Err(refuse_market(ctx, &MarketError::bad(why)));
                    }
                    units
                }
            };
            let req = crate::trade::BidSaleRequest {
                listing,
                quantity,
                source,
                presence: crate::module::Presence::Here,
            };
            return match crate::trade::sell_into_bid(ctx, &req) {
                Ok(sale) => {
                    info(ctx, sale.line);
                    // Doc 18 cut IC14 row 2 (lead ruling L2): the remedy, a second
                    // line on the typed verb only, so the policy's sale line and
                    // the executor's log lines do not change.
                    let quote = sale.quote.0.to_string();
                    let actor = ctx.actor;
                    ctx.out.offer_to_actor(
                        actor,
                        "market",
                        &crate::trade::SELL_REMEDY.replace("{quote}", &quote),
                        &[format!("+market/accept {quote}")],
                    );
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            };
        }
        Some(Err(why)) => return Err(refuse_market(ctx, &MarketError::bad(why))),
        None => {}
    }
    let Ok(object) = mush_core::match_object(ctx.w, ctx.actor, ctx.args.lhs().trim()) else {
        return Err(refuse(ctx, "No such asset."));
    };
    // Doc 47 CO.13: a governed core is sold with its title by its own family, never offered here.
    if ctx
        .w
        .module_state::<mush_economy::EconomyStore>()
        .is_some_and(|s| s.is_managed_core(object))
    {
        return Err(refuse(ctx, crate::trade::MANAGED_CORE_SALE));
    }
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_string();
    let Some(vendor) = resolve_vendor(ctx, &rhs) else {
        return Err(refuse(ctx, NO_SUCH_VENDOR));
    };
    let Some(instrument) = vendor_instrument(ctx, vendor) else {
        return Err(refuse(ctx, NO_SUCH_VENDOR));
    };
    match crate::trade::sell(ctx, &instrument, object, vendor) {
        Ok(contract) => {
            info(
                ctx,
                format!(
                    "Offered. Contract #{contract} already holds the vendor's payment — the \
                     money is committed before the goods move. Accept it (@contract/accept \
                     #{contract}), then hand the goods over with @vault/deposit. The vendor \
                     buys CUSTODY: your title record, and anything recorded against it, \
                     survives the sale."
                ),
            );
            Ok(())
        }
        Err(e) => Err(refuse_market(ctx, &e)),
    }
}

// ---- doc 48 cut EX.1a: the personal seller's verbs --------------------------------

/// The `key=value` words a personal-seller verb takes after its first word: `price=`,
/// `qty=`, `into=`, `to=`, `market=`, `days=`. An unknown word, or one given twice, is
/// `None` (the usage line).
#[derive(Clone, Debug, Default)]
struct SellerWords {
    price: Option<i64>,
    qty: Option<u64>,
    into: Option<u64>,
    to: Option<String>,
    market: Option<String>,
    days: Option<i64>,
    /// Doc 48 cut PL.9: `as=<org>`, the organization the actor lists for.
    as_org: Option<String>,
}

fn seller_words<'a>(words: impl Iterator<Item = &'a str>) -> Option<SellerWords> {
    let mut out = SellerWords::default();
    for word in words {
        let (key, value) = word.split_once('=')?;
        let value = value.trim();
        if value.is_empty() {
            return None;
        }
        let digits = value.strip_prefix('#').unwrap_or(value);
        let fresh = match key.to_ascii_lowercase().as_str() {
            "price" => out.price.replace(value.parse::<i64>().ok()?).is_none(),
            "qty" => out.qty.replace(value.parse::<u64>().ok()?).is_none(),
            "into" => out.into.replace(digits.parse::<u64>().ok()?).is_none(),
            "to" => out.to.replace(value.to_owned()).is_none(),
            "market" => out.market.replace(value.to_owned()).is_none(),
            "as" => out.as_org.replace(value.to_owned()).is_none(),
            "days" => out
                .days
                .replace(value.parse::<i64>().ok().filter(|d| *d > 0)?)
                .is_none(),
            _ => return None,
        };
        if !fresh {
            return None;
        }
    }
    Some(out)
}

/// The venue a personal listing trades in (`market=`, else the venue of the room the
/// actor stands in) and its currency.
fn seller_venue(
    ctx: &Ctx<'_>,
    named: Option<&str>,
) -> Result<(MarketId, mush_economy::InstrumentId), &'static str> {
    let market = match named {
        Some(name) => MarketId::new(name),
        None => gate_venue(ctx),
    }
    .ok_or(crate::seller::NAME_VENUE)?;
    let instrument = market_instrument(ctx.w, &market).ok_or(crate::seller::NO_CURRENCY)?;
    Ok((market, instrument))
}

/// Who a `+market/post` lists as: the actor, or with `as=<org>` (doc 48 cut PL.9) an
/// organization the actor acts for, by name, alias or id, with or without `org:`. An unknown,
/// hidden or foreign organization reads [`crate::seller::NOT_FOR_ORG`].
fn listing_seller(ctx: &Ctx<'_>, as_org: Option<&str>) -> Result<mush_org::PrincipalId, CmdError> {
    let Some(name) = as_org else {
        return Ok(mush_org::PrincipalId::Object(ctx.actor));
    };
    let name = name.strip_prefix("org:").unwrap_or(name);
    mush_economy::resolve_org_visible(ctx, name)
        .map(mush_org::PrincipalId::Organization)
        .filter(|org| mush_economy::acts_for(ctx.w, ctx.actor, org))
        .ok_or_else(|| CmdError::msg(crate::seller::NOT_FOR_ORG))
}

/// `to=<player>`: a player by name or `#dbref`.
fn named_player(ctx: &Ctx<'_>, name: &str) -> Option<mush_org::PrincipalId> {
    let who = match name.strip_prefix('#').and_then(parse_u64) {
        Some(n) => {
            let id = mush_core::ObjId(u32::try_from(n).ok()?);
            ctx.w
                .get(id)
                .filter(|o| matches!(o.kind, mush_core::ObjKind::Player))
                .map(|_| id)
        }
        None => ctx.w.resolve_player(name),
    }?;
    Some(mush_org::PrincipalId::Object(who))
}

/// The private-offer clause a posted line carries.
fn for_only(ctx: &Ctx<'_>, to: Option<&mush_org::PrincipalId>) -> String {
    match to {
        Some(mush_org::PrincipalId::Object(who)) => crate::seller::FOR_ONLY.replace(
            "{who}",
            &ctx.w
                .get(*who)
                .map(|o| o.name.to_string())
                .unwrap_or_default(),
        ),
        _ => String::new(),
    }
}

/// `+market/post <lot> price=<n> [to=<player>] [market=<venue>] [days=<n>] [as=<org>]` — list
/// one exact lot (doc 48 cut EX.1a; Q-48-49), for an organization the actor acts for with
/// `as=` (PL.9).
fn post(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    // Doc 48 cut EX.2: `#<object>` lists one titled object (a hull).
    if raw.starts_with('#') {
        return post_object(ctx, &raw);
    }
    let mut words = raw.split_whitespace();
    let lot = words.next().and_then(mush_inventory::LotId::parse);
    let parsed = seller_words(words);
    let (Some(lot), Some(parsed)) = (lot, parsed) else {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    };
    if parsed.qty.is_some() || parsed.into.is_some() {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    }
    let Some(price) = parsed.price else {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    };
    let seller = listing_seller(ctx, parsed.as_org.as_deref())?;
    let (market, instrument) = match seller_venue(ctx, parsed.market.as_deref()) {
        Ok(venue) => venue,
        Err(line) => return Err(CmdError::msg(line)),
    };
    let private_to = match parsed.to.as_deref() {
        None => None,
        Some(name) => match named_player(ctx, name) {
            Some(who) => Some(who),
            None => return Err(CmdError::msg(crate::seller::NO_SUCH_PLAYER)),
        },
    };
    let spec = crate::seller::PersonalAsk {
        seller,
        market,
        instrument: instrument.clone(),
        lot,
        price: Amount::from_minor(price),
        private_to: private_to.clone(),
        ttl_secs: parsed
            .days
            .map_or(crate::seller::PERSONAL_LISTING_TTL_SECS, |d| {
                d.saturating_mul(86_400)
            }),
    };
    let id = match crate::seller::post_ask(ctx, spec) {
        Ok(id) => id,
        Err(e) => return Err(refuse_market(ctx, &e)),
    };
    let listing = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.listing(id).cloned());
    let (name, qty) = listing.as_ref().map_or((String::new(), 0), |l| {
        (
            ctx.w
                .module_state::<MarketStore>()
                .and_then(|s| s.entry_of(&l.catalog).map(|e| e.name.to_string()))
                .unwrap_or_else(|| l.catalog.code.to_string()),
            l.quantity,
        )
    });
    let listing_id = id.0.to_string();
    let posted = crate::seller::ASK_POSTED
        .replace("{listing}", &listing_id)
        .replace("{qty}", &qty.to_string())
        .replace("{name}", &name)
        .replace(
            "{price}",
            &money(ctx.w, Some(&instrument), Amount::from_minor(price)),
        )
        .replace("{to}", &for_only(ctx, private_to.as_ref()));
    let away = crate::seller::POSTED_AWAY.replace("{listing}", &listing_id);
    lines(ctx, vec![posted, away]);
    Ok(())
}

/// `+market/post #<object> price=<n> [to=<player>] [market=<venue>] [days=<n>] [as=<org>]` —
/// list one titled object you hold (doc 48 cut EX.2; Q-48-7, -52), or that an organization you
/// act for holds (PL.9: a facility).
fn post_object(ctx: &mut Ctx<'_>, raw: &str) -> Result<(), CmdError> {
    let mut words = raw.split_whitespace();
    let object = words
        .next()
        .and_then(|w| w.strip_prefix('#'))
        .and_then(parse_u64)
        .and_then(|n| u32::try_from(n).ok())
        .map(mush_core::ObjId);
    let parsed = seller_words(words);
    let (Some(object), Some(parsed)) = (object, parsed) else {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    };
    if parsed.qty.is_some() || parsed.into.is_some() {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    }
    let Some(price) = parsed.price else {
        return Err(CmdError::msg(crate::seller::POST_USAGE));
    };
    let seller = listing_seller(ctx, parsed.as_org.as_deref())?;
    let (market, instrument) = match seller_venue(ctx, parsed.market.as_deref()) {
        Ok(venue) => venue,
        Err(line) => return Err(CmdError::msg(line)),
    };
    let private_to = match parsed.to.as_deref() {
        None => None,
        Some(name) => match named_player(ctx, name) {
            Some(who) => Some(who),
            None => return Err(CmdError::msg(crate::seller::NO_SUCH_PLAYER)),
        },
    };
    let spec = crate::seller::PersonalAssetAsk {
        seller,
        market,
        instrument: instrument.clone(),
        object,
        price: Amount::from_minor(price),
        private_to: private_to.clone(),
        ttl_secs: parsed
            .days
            .map_or(crate::seller::PERSONAL_LISTING_TTL_SECS, |d| {
                d.saturating_mul(86_400)
            }),
    };
    let id = match crate::seller::post_asset(ctx, spec) {
        Ok(id) => id,
        Err(e) => return Err(refuse_market(ctx, &e)),
    };
    let name = ctx
        .w
        .get(object)
        .map(|o| o.name.to_string())
        .unwrap_or_default();
    let listing_id = id.0.to_string();
    let posted = crate::seller::ASSET_POSTED
        .replace("{name}", &name)
        .replace("{listing}", &listing_id)
        .replace(
            "{price}",
            &money(ctx.w, Some(&instrument), Amount::from_minor(price)),
        )
        .replace("{to}", &for_only(ctx, private_to.as_ref()));
    let away = crate::seller::POSTED_AWAY.replace("{listing}", &listing_id);
    lines(ctx, vec![posted, away]);
    Ok(())
}

/// `+market/bid <ruleset>:<code> qty=<n> price=<n> into=<vault> [to=<player>]
/// [market=<venue>] [days=<n>]` — post a bid, escrowed at once (doc 48 cut EX.1a;
/// Q-48-50).
fn bid(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let mut words = raw.split_whitespace();
    let catalog = words.next().and_then(parse_catalog);
    let parsed = seller_words(words);
    let (Some(catalog), Some(parsed)) = (catalog, parsed.filter(|p| p.as_org.is_none())) else {
        return Err(CmdError::msg(crate::seller::BID_USAGE));
    };
    let (Some(price), Some(quantity), Some(into)) = (parsed.price, parsed.qty, parsed.into) else {
        return Err(CmdError::msg(crate::seller::BID_USAGE));
    };
    let (market, instrument) = match seller_venue(ctx, parsed.market.as_deref()) {
        Ok(venue) => venue,
        Err(line) => return Err(CmdError::msg(line)),
    };
    let private_to = match parsed.to.as_deref() {
        None => None,
        Some(name) => match named_player(ctx, name) {
            Some(who) => Some(who),
            None => return Err(CmdError::msg(crate::seller::NO_SUCH_PLAYER)),
        },
    };
    let spec = crate::seller::PersonalBid {
        bidder: mush_org::PrincipalId::Object(ctx.actor),
        market,
        instrument: instrument.clone(),
        catalog: catalog.clone(),
        into: mush_inventory::EndpointRef(mush_economy::VaultId(into)),
        price: Amount::from_minor(price),
        quantity,
        private_to: private_to.clone(),
        ttl_secs: parsed
            .days
            .map_or(crate::seller::PERSONAL_LISTING_TTL_SECS, |d| {
                d.saturating_mul(86_400)
            }),
    };
    let id = match crate::seller::post_bid(ctx, spec) {
        Ok(id) => id,
        Err(e) => return Err(refuse_market(ctx, &e)),
    };
    let name = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|s| s.entry_of(&catalog).map(|e| e.name.to_string()))
        .unwrap_or_else(|| catalog.code.to_string());
    let total = i64::try_from(quantity)
        .ok()
        .and_then(|q| price.checked_mul(q))
        .map_or(Amount::ZERO, Amount::from_minor);
    let listing_id = id.0.to_string();
    let posted = crate::seller::BID_POSTED
        .replace("{listing}", &listing_id)
        .replace("{qty}", &quantity.to_string())
        .replace("{name}", &name)
        .replace(
            "{price}",
            &money(ctx.w, Some(&instrument), Amount::from_minor(price)),
        )
        .replace("{total}", &money(ctx.w, Some(&instrument), total))
        .replace("{to}", &for_only(ctx, private_to.as_ref()));
    let away = crate::seller::POSTED_AWAY.replace("{listing}", &listing_id);
    lines(ctx, vec![posted, away]);
    Ok(())
}

/// `+market/withdraw <listing>` — take one's own listing or bid down (doc 48 cut EX.1a).
fn withdraw(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let mut words = raw.split_whitespace();
    let (Some(id), None) = (
        words.next().and_then(parse_u64).map(ListingId),
        words.next(),
    ) else {
        return Err(CmdError::msg(crate::seller::WITHDRAW_USAGE));
    };
    match crate::seller::withdraw_own(ctx, id) {
        Ok(listing) => {
            let line = if listing.source.is_wanted() {
                crate::seller::BID_WITHDRAWN
            } else {
                crate::seller::WITHDRAWN
            };
            info(ctx, line.replace("{listing}", &id.0.to_string()));
            Ok(())
        }
        Err(crate::api::MarketError::NoStanding(_)) => {
            // EXT-P2-9: if a prior withdrawal's `LotOp::Release` has not landed yet
            // (e.g. across a crash/reboot), let the custodian re-stage it cleanly.
            match crate::api::retry_withdrawn_release(ctx, id) {
                Ok(()) => {
                    info(
                        ctx,
                        crate::seller::WITHDRAWN.replace("{listing}", &id.0.to_string()),
                    );
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        Err(e) => Err(refuse_market(ctx, &e)),
    }
}

/// `+market/mine` — one's own listings and bids (doc 48 cut EX.1a).
fn mine(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = mush_org::PrincipalId::Object(ctx.actor);
    let mine: Vec<crate::record::Listing> = ctx
        .w
        .module_state::<MarketStore>()
        .map(|s| s.personal_listings_of(&me).cloned().collect())
        .unwrap_or_default();
    // Doc 48e (exchange G29; 48d H-27): what the actor listed `as=<org>` (PL.9), under each
    // organization it acts for.
    let orgs: std::collections::BTreeSet<mush_org::OrgId> = ctx
        .w
        .module_state::<mush_org::OrgStore>()
        .map(|st| {
            st.state()
                .member_orgs(ctx.actor)
                .chain(st.state().grant_orgs(ctx.actor))
                .collect()
        })
        .unwrap_or_default();
    let as_orgs: Vec<Vec<crate::record::Listing>> = orgs
        .into_iter()
        .map(mush_org::PrincipalId::Organization)
        .filter(|org| mush_economy::acts_for(ctx.w, ctx.actor, org))
        .filter_map(|org| {
            let listed: Vec<crate::record::Listing> = ctx
                .w
                .module_state::<MarketStore>()
                .map(|s| s.personal_listings_of(&org).cloned().collect())
                .unwrap_or_default();
            (!listed.is_empty()).then_some(listed)
        })
        .collect();
    if mine.is_empty() && as_orgs.is_empty() {
        info(ctx, crate::seller::MINE_NONE);
        return Ok(());
    }
    let mut out = vec![crate::seller::MINE_HEAD.to_string()];
    out.extend(mine.iter().map(|l| listing_line(ctx, l)));
    out.push(
        crate::seller::MINE_COUNT
            .replace("{n}", &mine.len().to_string())
            .replace("{cap}", &crate::record::MAX_LISTINGS_PER_SELLER.to_string()),
    );
    for listed in &as_orgs {
        let name = listed
            .first()
            .map(|l| crate::seller::seller_name(ctx.w, l))
            .unwrap_or_default();
        out.push(crate::seller::MINE_AS_ORG.replace("{org}", &name));
        out.extend(listed.iter().map(|l| listing_line(ctx, l)));
    }
    lines(ctx, out);
    Ok(())
}

fn orders(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let me = mush_org::PrincipalId::Object(ctx.actor);
    let mut out: Vec<String> = ctx
        .w
        .module_state::<MarketStore>()
        .map(|s| {
            s.quotes_of_buyer(&me)
                .take(crate::store::MARKET_PAGE_MAX)
                .map(|q| {
                    let instrument = quote_instrument(ctx.w, q);
                    format!(
                        "#{} {} × {} = {}{}",
                        q.id,
                        q.quantity,
                        money(ctx.w, instrument.as_ref(), q.price),
                        money(ctx.w, instrument.as_ref(), q.total()),
                        match (q.contract, q.settled) {
                            (_, Some(s)) => format!(" — settled ({})", s.transaction),
                            (Some(c), None) => format!(" — contract #{c}"),
                            (None, None) => format!(" — open until {}", q.expires.at),
                        }
                    )
                })
                .collect()
        })
        .unwrap_or_default();
    if out.is_empty() {
        out.push("You have no orders.".to_string());
    }
    lines(ctx, out);
    Ok(())
}

fn vendors(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let viewer = ctx.actor;
    // Filter, then page (E6b verify fold D3): a hidden vendor is **absent**, so a
    // member's page and a non-member's page truncate the same way.
    let mut out: Vec<String> = ctx
        .w
        .module_state::<MarketStore>()
        .map(|s| {
            s.vendors()
                .filter(|v| v.is_trading() && api::may_list_vendor(ctx.w, viewer, v))
                .take(crate::record::MAX_VENDORS)
                .map(|v| format!("#{} {} — {}", v.id, v.name, v.market))
                .collect()
        })
        .unwrap_or_default();
    if out.is_empty() {
        out.push("Nobody is trading.".to_string());
    }
    lines(ctx, out);
    Ok(())
}

fn resolve_vendor(ctx: &Ctx<'_>, s: &str) -> Option<VendorId> {
    let s = s.trim();
    if let Some(n) = parse_u64(s) {
        let id = VendorId(n);
        return ctx
            .w
            .module_state::<MarketStore>()
            .and_then(|st| st.vendor(id))
            .filter(|v| api::may_list_vendor(ctx.w, ctx.actor, v))
            .map(|v| v.id);
    }
    let lower = s.to_ascii_lowercase();
    ctx.w
        .module_state::<MarketStore>()?
        .vendors()
        .find(|v| v.name.to_ascii_lowercase() == lower && api::may_list_vendor(ctx.w, ctx.actor, v))
        .map(|v| v.id)
}

/// One existence-hiding refusal, counted by the economy's C16 telemetry.
fn refuse(ctx: &mut Ctx<'_>, why: &'static str) -> CmdError {
    refuse_market(ctx, &MarketError::NoStanding(why))
}

// ---- @market ---------------------------------------------------------------

fn market_admin(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // ---- E7r2: P1 — the authority is now PER SUB-VERB, not per command ----
    //
    // `@market` was staff-only for all three switches, and doc 10 §11's proving loop
    // asks that **no arrow needs a staff act** — a run that produced a lot has to be
    // sellable by the principal that produced it. Registering vendors, funding them
    // from a faucet, loading catalogue packs, registering market makers and retiring a
    // shop stay staff acts; `@market/vendor stock` and `/withdraw` become acts of the
    // vendor's **own organization** (`may_stock_for`), and only for a lot-represented
    // good — the arm that mints title as a side effect of stocking is still staff-only
    // and still checked inside `api::list_goods`.
    if ctx.switches.has("vendor") {
        return admin_vendor(ctx);
    }
    require_staff(ctx)?;
    if ctx.switches.has("catalog") {
        admin_catalog(ctx)
    } else if ctx.switches.has("source") {
        admin_source(ctx)
    } else {
        Err(CmdError::msg("Usage: @market/catalog|vendor|source …"))
    }
}

/// **Whether this actor may stock or withdraw for that vendor** (E7r2 P1).
///
/// Staff, or a principal `mush_economy::acts_for` answers true for over the vendor's
/// own organization — E3's own authority, asked through the economy's exported seam and
/// rebuilt nowhere. A vendor that does not exist answers `false`, so the refusal a
/// stranger gets is the one an unknown vendor gets.
fn may_stock_for(ctx: &Ctx<'_>, vendor: VendorId) -> bool {
    if api::is_staff(ctx.w, ctx.actor) {
        return true;
    }
    ctx.w
        .module_state::<MarketStore>()
        .and_then(|s| s.vendor(vendor).map(|v| v.org))
        .is_some_and(|org| {
            mush_economy::acts_for(ctx.w, ctx.actor, &mush_org::PrincipalId::Organization(org))
        })
}

fn admin_catalog(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_string();
    let mut words = lhs.split_whitespace();
    let verb = words.next().unwrap_or("list").to_ascii_lowercase();
    let rest: Vec<&str> = words.collect();
    match verb.as_str() {
        "load" => {
            let Some(pack) = rest.first().copied() else {
                return Err(CmdError::msg("Usage: @market/catalog load <pack>"));
            };
            // **The pack name is validated before it becomes a filename** (independent
            // verify fold, D9). It went from `words` straight to
            // `SrCatalogSource::pack`, which does `direct.join(format!("{pack}.json"))`,
            // and `check_entry`'s byte rule runs only on the **entries** — after the
            // file has been opened, read and parsed. So `@market/catalog load
            // ../e6c-outside-probe` opened a file outside the configured root from the
            // world task, and the refusal echoed the resolved absolute path and told
            // "exists but is not a loadable pack" apart from "no such pack". It is the
            // rule `check_entry` already applies to `e.pack`, applied one step earlier,
            // and it renders the **same** refusal a missing pack gets so it is not an
            // existence oracle either.
            if !is_pack_name(pack) {
                return Err(CmdError::msg(format!(
                    "No content source on this server defines pack '{pack}'."
                )));
            }
            match crate::module::pack_entries(ctx, pack) {
                None => Err(CmdError::msg(format!(
                    "No content source on this server defines pack '{pack}'."
                ))),
                // A bad entry fails the PACK and names the file; the server keeps
                // running, which is the whole of B3's rule.
                Some(Err(why)) => Err(CmdError::msg(format!(
                    "Pack '{pack}' was not loaded: {why}"
                ))),
                Some(Ok(entries)) => match crate::api::load_pack(ctx, pack, entries) {
                    Ok(r) => {
                        info(
                            ctx,
                            format!(
                                "Pack '{}' loaded: {} entries ({} new, {} versioned, {} dropped).",
                                r.pack, r.entries, r.added, r.updated, r.dropped
                            ),
                        );
                        Ok(())
                    }
                    Err(e) => Err(refuse_market(ctx, &e)),
                },
            }
        }
        "list" => {
            let want = rest.first().copied();
            let mut out: Vec<String> = ctx
                .w
                .module_state::<MarketStore>()
                .map(|s| {
                    s.entries()
                        .filter(|e| want.is_none_or(|p| e.pack == p))
                        .take(crate::store::MARKET_PAGE_MAX)
                        .map(|e| {
                            format!(
                                "{}:{} v{} — {} [{} · {}]",
                                e.catalog.ruleset,
                                e.catalog.code,
                                e.definition_version,
                                e.name,
                                e.representation.label(),
                                e.legality.label()
                            )
                        })
                        .collect()
                })
                .unwrap_or_default();
            if out.is_empty() {
                out.push("The catalog is empty.".to_string());
            }
            lines(ctx, out);
            Ok(())
        }
        "show" => {
            let Some(catalog) = rest.first().copied().and_then(parse_catalog) else {
                return Err(CmdError::msg(
                    "Usage: @market/catalog show <ruleset>:<code>",
                ));
            };
            let Some(e) = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.entry_of(&catalog).cloned())
            else {
                return Err(refuse(ctx, NO_SUCH_ENTRY));
            };
            let out = vec![
                format!("{}:{} — {}", e.catalog.ruleset, e.catalog.code, e.name),
                format!(
                    "  pack {} v{} · {} · {} · {}",
                    e.pack,
                    e.definition_version,
                    e.representation.label(),
                    e.legality.label(),
                    if e.stackable { "stackable" } else { "single" }
                ),
                format!(
                    "  baseline (a REFERENCE price, never charged): {}",
                    e.baseline.map_or("—".to_string(), |b| money(
                        ctx.w,
                        catalog_instrument(ctx.w).as_ref(),
                        b
                    ))
                ),
                format!(
                    "  availability: {}",
                    match &e.availability {
                        crate::record::AvailabilityRule::None => "stocked".to_string(),
                        crate::record::AvailabilityRule::Attested => "attested".to_string(),
                        crate::record::AvailabilityRule::Test {
                            skill, threshold, ..
                        } => format!("test {skill} vs {threshold}"),
                    }
                ),
            ];
            lines(ctx, out);
            Ok(())
        }
        _ => Err(CmdError::msg("Usage: @market/catalog load|list|show …")),
    }
}

fn admin_vendor(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_string();
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_string();
    let mut words = lhs.split_whitespace();
    let verb = words.next().unwrap_or("").to_ascii_lowercase();
    let target: Vec<&str> = words.collect();
    let opts = parse_opts(&rhs);
    match verb.as_str() {
        "create" => {
            require_staff(ctx)?;
            let Some(org) = target
                .first()
                .and_then(|s| parse_u64(s))
                .map(mush_org::OrgId)
            else {
                return Err(CmdError::msg(
                    "Usage: @market/vendor create <org>=<vault> [name=] [market=] [buy=]",
                ));
            };
            let Some(vault) = rhs
                .split_whitespace()
                .next()
                .and_then(parse_u64)
                .map(mush_economy::VaultId)
            else {
                return Err(CmdError::msg("Name the vendor's storefront vault."));
            };
            let market = opts
                .get("market")
                .and_then(|m| MarketId::new(m))
                .or_else(|| MarketId::new("default"));
            let Some(market) = market else {
                return Err(CmdError::msg("That is not a venue name."));
            };
            let instrument = ctx
                .w
                .module_state::<mush_economy::EconomyStore>()
                .and_then(|s| {
                    s.snapshot()
                        .accounts_of(&mush_org::PrincipalId::Organization(org))
                        .next()
                        .map(|a| a.instrument.clone())
                });
            let Some(instrument) = instrument else {
                return Err(refuse(ctx, NO_SUCH_VENDOR));
            };
            let name = opts
                .get("name")
                .cloned()
                .unwrap_or_else(|| format!("vendor {org}"));
            let buy = opts
                .get("buy")
                .and_then(|s| s.parse::<u32>().ok())
                .unwrap_or(300);
            match crate::api::register_vendor(
                ctx,
                &instrument,
                org,
                vault,
                market,
                SmolStr::new(name),
                buy,
            ) {
                Ok(id) => {
                    info(ctx, format!("Vendor #{id} registered."));
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        "fund" => {
            require_staff(ctx)?;
            let Some(vendor) = target.first().and_then(|s| parse_u64(s)).map(VendorId) else {
                return Err(CmdError::msg(
                    "Usage: @market/vendor fund <vendor>=<amount> faucet=<id> [period=<secs>]",
                ));
            };
            let Some(amount) = rhs
                .split_whitespace()
                .next()
                .and_then(|s| s.parse::<i64>().ok())
                .map(Amount::from_minor)
            else {
                return Err(CmdError::msg("Name an amount."));
            };
            let Some(faucet) = opts
                .get("faucet")
                .and_then(mush_org::SystemPrincipalId::new)
            else {
                return Err(CmdError::msg(
                    "Name the registered faucet the drip comes from (faucet=<id>). There is no \
                     other route: a vendor is funded by capitalization, by sales, or by an \
                     attributed drip under the [economy] mint cap.",
                ));
            };
            let period = opts
                .get("period")
                .and_then(|s| s.parse::<i64>().ok())
                .unwrap_or(86_400);
            let Some(credit) = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.vendor(vendor).map(|v| v.account))
            else {
                return Err(refuse(ctx, NO_SUCH_VENDOR));
            };
            let faucet_account = ctx
                .w
                .module_state::<mush_economy::EconomyStore>()
                .and_then(|s| {
                    s.snapshot()
                        .accounts_of(&mush_org::PrincipalId::System(faucet.clone()))
                        .next()
                        .map(|a| a.id)
                });
            let Some(faucet_account) = faucet_account else {
                return Err(CmdError::msg("That faucet has no account on this server."));
            };
            match crate::api::fund_from_faucet(
                ctx,
                &faucet,
                faucet_account,
                credit,
                amount,
                period,
                "market.funding",
            ) {
                Ok(id) => {
                    info(ctx, format!("Funding obligation #{id} created."));
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        "stock" => {
            let Some(vendor) = target.first().and_then(|s| parse_u64(s)).map(VendorId) else {
                return Err(CmdError::msg(
                    "Usage: @market/vendor stock <vendor>=<ruleset>:<code> price=<n> [qty=<n>] …",
                ));
            };
            let Some(catalog) = rhs.split_whitespace().next().and_then(parse_catalog) else {
                return Err(CmdError::msg("Name what is being stocked."));
            };
            // E7r2 P1: an organization's own officer may stock it. `list_goods` still
            // refuses a non-lot representation to a non-staff actor below, so the
            // title-minting arm keeps the authority it always had.
            if !may_stock_for(ctx, vendor) {
                return Err(refuse(ctx, NO_SUCH_VENDOR));
            }
            let staff = api::is_staff(ctx.w, ctx.actor);
            let Some(price) = opts
                .get("price")
                .and_then(|s| s.parse::<i64>().ok())
                .map(Amount::from_minor)
            else {
                return Err(CmdError::msg("Name a price."));
            };
            let qty = opts
                .get("qty")
                .and_then(|s| s.parse::<u64>().ok())
                .unwrap_or(1);
            let object = if let Some(s) = opts.get("object") {
                if !staff {
                    // Non-staff actors may only stock lot-represented goods;
                    // never run `match_object` on arbitrary object refs here.
                    return Err(CmdError::msg("Only an asset listing names an object."));
                }
                mush_core::match_object(ctx.w, ctx.actor, s).ok()
            } else {
                None
            };
            let vault = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.vendor(vendor).map(|v| v.vault));
            let Some(vault) = vault else {
                return Err(refuse(ctx, NO_SUCH_VENDOR));
            };
            let now = ctx.w.now();
            // ---- E7r2: P1 — `endpoint=<vault>` selects the lot supply ----
            //
            // The commodity defaults to the catalogue **code**, which is the mapping
            // the corridor pack already uses (`tacsim:iron` sells `iron`), and
            // `commodity=` overrides it for a pack that names them differently. The
            // grade is the listing's advertisement and rides onto the buyer's lot.
            let lot_endpoint = opts
                .get("endpoint")
                .and_then(|s| s.parse::<u64>().ok())
                .map(|id| mush_inventory::EndpointRef(mush_economy::VaultId(id)));
            let source = match lot_endpoint {
                Some(endpoint) => {
                    let raw = opts
                        .get("commodity")
                        .map_or_else(|| catalog.code.to_string(), ToString::to_string);
                    let Ok(commodity) = mush_core::CanonicalId::new(&raw) else {
                        return Err(CmdError::msg("That is not a commodity id."));
                    };
                    let grade = opts
                        .get("grade")
                        .and_then(|s| s.parse::<u8>().ok())
                        .unwrap_or(0);
                    if grade > mush_inventory::MAX_GRADE {
                        return Err(CmdError::msg(format!(
                            "A grade is 0 to {}.",
                            mush_inventory::MAX_GRADE
                        )));
                    }
                    // Doc 39 cut IN.2: `lot=<id>` sells that one lot itself, at its own
                    // commodity, grade and quantity. Parse syntax first, then gate on
                    // `mush_inventory::may_take` BEFORE reading `f.lots`, so a vendor
                    // officer cannot probe lot IDs/commodities/quantities in vaults they
                    // have no standing to withdraw from.
                    let requested_lot = match opts.get("lot") {
                        None => None,
                        Some(raw) => {
                            let Some(id) = mush_inventory::LotId::parse(raw) else {
                                return Err(CmdError::msg("That is not a lot id."));
                            };
                            Some(id)
                        }
                    };
                    if !mush_inventory::may_take(ctx.w, ctx.actor, endpoint) {
                        return Err(refuse(ctx, NO_SUCH_LISTING));
                    }
                    let exact = match requested_lot {
                        None => None,
                        Some(id) => {
                            let found = crate::module::lot_supply(ctx.w).and_then(|f| {
                                ctx.action_state(&f.lots, &id).ok().flatten().cloned()
                            });
                            match found {
                                Some(lot)
                                    if lot.endpoint() == endpoint
                                        && lot.commodity() == &commodity
                                        && lot.quantity() == qty =>
                                {
                                    Some(id)
                                }
                                _ => {
                                    return Err(CmdError::msg(
                                        "That endpoint holds no such lot of that good and \
                                         quantity.",
                                    ));
                                }
                            }
                        }
                    };
                    let grade = match exact.and_then(|id| {
                        crate::module::lot_supply(ctx.w).and_then(|f| {
                            ctx.action_state(&f.lots, &id)
                                .ok()
                                .flatten()
                                .map(|l| l.grade())
                        })
                    }) {
                        Some(own) => own.get(),
                        None => grade,
                    };
                    Supply::Lot {
                        endpoint: crate::record::LotEndpoint(endpoint),
                        commodity: crate::record::LotCommodity(commodity),
                        grade,
                        lot: exact,
                    }
                }
                None => match opts.get("lead").and_then(|s| s.parse::<i64>().ok()) {
                    Some(lead) => Supply::Procurement {
                        lead: mush_economy::EconomicDeadline {
                            clock: mush_economy::EconomicClock::RealUtc,
                            at: now.saturating_add(lead.max(60)),
                        },
                    },
                    None => match opts.get("source").and_then(|s| parse_u64(s)) {
                        Some(n) => Supply::Market {
                            source: MarketSourceId(n),
                        },
                        None => Supply::Stock { vault },
                    },
                },
            };
            // Everything but the lot supply stays a staff act: `Supply::Stock`,
            // `Supply::Market` and `Supply::Procurement` advertise a counter against
            // the shop's own balance sheet, and the `Asset` arm MINTS TITLE as a side
            // effect of publishing. Doc 18 cut IC7: a `Supply::Stock` listing of a
            // lot-represented good is a Draw from the vendor's own storefront pool —
            // matter the org holds, checked against the pool by `list_goods` — so the
            // org's officer may publish it too.
            let drawn = matches!(source, Supply::Stock { .. })
                && ctx
                    .w
                    .module_state::<MarketStore>()
                    .and_then(|s| s.entry_of(&catalog))
                    .is_some_and(|e| e.representation == crate::record::Representation::Lot);
            if !staff && !matches!(source, Supply::Lot { .. }) && !drawn {
                return Err(CmdError::msg("Permission denied."));
            }
            let days = opts
                .get("days")
                .and_then(|s| s.parse::<i64>().ok())
                .unwrap_or(14);
            // Doc 18 cut IC0: a lot listing stands no longer than the hold behind it
            // (`RESERVATION_TTL_IC_DAYS`); `api::list_goods` cuts the real-time window
            // to the hold's at the world's rate, and this is the day count's own cap.
            // Doc 48e (exchange G28; 48d Low): an exact lot's hold has no clock, so it is not
            // cut (`api::list_goods`' own rule, Q-48-54).
            let days = if matches!(source, Supply::Lot { .. }) && source.exact_lot().is_none() {
                days.min(mush_inventory::RESERVATION_TTL_IC_DAYS)
            } else {
                days
            };
            match crate::api::list_goods(
                ctx,
                crate::api::ListingSpec {
                    vendor,
                    catalog,
                    price,
                    quantity: qty,
                    source,
                    object,
                    visibility: if opts.contains_key("hidden") {
                        MarketVisibility::Hidden
                    } else {
                        MarketVisibility::Public
                    },
                    ttl_secs: days.saturating_mul(86_400),
                    private_to: None,
                },
            ) {
                Ok(id) => {
                    info(ctx, format!("Listing #{id} published."));
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        // ---- E7r2: P1 — the release path, as a SWITCH on an existing verb ----
        //
        // `api::withdraw_listing` has existed since E6c with no command behind it, and
        // a lot listing's hold needs one: a lapse is the sweep's, but a seller changing
        // their mind is an act. It is a new **sub-verb**, not a new primary verb, so
        // the pinned allowlist gains no stanza and `PINNED_BASELINE` does not move.
        "withdraw" => {
            let Some(listing) = target.first().and_then(|s| parse_u64(s)).map(ListingId) else {
                return Err(CmdError::msg("Usage: @market/vendor withdraw <listing>"));
            };
            // Existence-hiding: a listing this actor may not see and one that does not
            // exist read the same line, through the same predicate `+market/show` uses.
            let visible = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.listing(listing).cloned())
                .filter(|l| may_view_listing(ctx.w, ctx.actor, l));
            let Some(l) = visible else {
                return match crate::api::retry_withdrawn_release(ctx, listing) {
                    Ok(()) => {
                        info(
                            ctx,
                            format!(
                                "Listing #{listing} withdrawn. Any inventory it held is released \
                                 back to its endpoint."
                            ),
                        );
                        Ok(())
                    }
                    Err(e) => Err(refuse_market(ctx, &e)),
                };
            };
            if !api::is_staff(ctx.w, ctx.actor)
                && (l.is_personal() || !may_stock_for(ctx, l.vendor))
            {
                return Err(refuse(ctx, NO_SUCH_LISTING));
            }
            match crate::api::withdraw_listing(ctx, listing) {
                Ok(()) => {
                    info(
                        ctx,
                        format!(
                            "Listing #{listing} withdrawn. Any inventory it held is released \
                             back to its endpoint."
                        ),
                    );
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        "retire" => {
            require_staff(ctx)?;
            let Some(vendor) = target.first().and_then(|s| parse_u64(s)).map(VendorId) else {
                return Err(CmdError::msg("Usage: @market/vendor retire <vendor>"));
            };
            match crate::api::retire_vendor(ctx, vendor) {
                Ok(n) => {
                    info(
                        ctx,
                        format!(
                            "Vendor #{vendor} retired; {n} listing(s) withdrawn. Its live \
                             contracts still settle."
                        ),
                    );
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        _ => Err(CmdError::msg(
            "Usage: @market/vendor create|fund|stock|retire …",
        )),
    }
}

fn admin_source(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_string();
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_string();
    let mut words = lhs.split_whitespace();
    let verb = words.next().unwrap_or("").to_ascii_lowercase();
    let target: Vec<&str> = words.collect();
    let opts = parse_opts(&rhs);
    match verb.as_str() {
        "create" => {
            let Some(org) = target
                .first()
                .and_then(|s| parse_u64(s))
                .map(mush_org::OrgId)
            else {
                return Err(CmdError::msg(
                    "Usage: @market/source create <org>=<vault> [market=] [spread=] [volume=] \
                     [loss=] [window=]",
                ));
            };
            let Some(vault) = rhs
                .split_whitespace()
                .next()
                .and_then(parse_u64)
                .map(mush_economy::VaultId)
            else {
                return Err(CmdError::msg("Name the maker's inventory vault."));
            };
            let Some(market) = opts
                .get("market")
                .and_then(|m| MarketId::new(m))
                .or_else(|| MarketId::new("default"))
            else {
                return Err(CmdError::msg("That is not a venue name."));
            };
            let instrument = ctx
                .w
                .module_state::<mush_economy::EconomyStore>()
                .and_then(|s| {
                    s.snapshot()
                        .accounts_of(&mush_org::PrincipalId::Organization(org))
                        .next()
                        .map(|a| a.instrument.clone())
                });
            let Some(instrument) = instrument else {
                return Err(refuse(ctx, api::NO_SUCH_SOURCE));
            };
            let num =
                |k: &str, d: i64| opts.get(k).and_then(|s| s.parse::<i64>().ok()).unwrap_or(d);
            match crate::api::create_source(
                ctx,
                &instrument,
                org,
                vault,
                market,
                num("spread", 0),
                Amount::from_minor(num("volume", 0)),
                Amount::from_minor(num("loss", 0)),
                num("window", 86_400),
            ) {
                Ok(id) => {
                    info(ctx, format!("Market maker #{id} registered."));
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        "budget" => {
            let Some(id) = target
                .first()
                .and_then(|s| parse_u64(s))
                .map(MarketSourceId)
            else {
                return Err(CmdError::msg(
                    "Usage: @market/source budget <source>=volume=<n> loss=<n> spread=<n>",
                ));
            };
            let a = |k: &str| {
                opts.get(k)
                    .and_then(|s| s.parse::<i64>().ok())
                    .map(Amount::from_minor)
            };
            match crate::api::budget_source(
                ctx,
                id,
                a("volume"),
                a("loss"),
                opts.get("spread").and_then(|s| s.parse::<i64>().ok()),
            ) {
                Ok(()) => {
                    info(ctx, format!("Market maker #{id} re-budgeted."));
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        "halt" => {
            let Some(id) = target
                .first()
                .and_then(|s| parse_u64(s))
                .map(MarketSourceId)
            else {
                return Err(CmdError::msg(
                    "Usage: @market/source halt <source> [on|off]",
                ));
            };
            let on = !target.get(1).is_some_and(|w| w.eq_ignore_ascii_case("off"));
            match crate::api::halt_source(ctx, id, on) {
                Ok(()) => {
                    info(
                        ctx,
                        format!(
                            "Market maker #{id} {}. Its outstanding quotes settle nothing.",
                            if on { "halted" } else { "resumed" }
                        ),
                    );
                    Ok(())
                }
                Err(e) => Err(refuse_market(ctx, &e)),
            }
        }
        _ => Err(CmdError::msg("Usage: @market/source create|budget|halt …")),
    }
}

/// Whether a word is a usable pack **name** — the one `check_entry` already applies to
/// `CatalogEntry.pack`, asked before the name reaches a filesystem join (D9).
///
/// Non-empty, at most `record::MAX_PACK_BYTES` long, and `[A-Za-z0-9._-]` throughout —
/// which excludes `/`, `\` and every traversal by construction rather than by
/// enumerating them.
fn is_pack_name(pack: &str) -> bool {
    !pack.is_empty()
        && pack.len() <= crate::record::MAX_PACK_BYTES
        && pack
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'.' | b'-' | b'_'))
}

/// `key=value` options out of the right-hand side — the shape every E-series verb
/// takes. Bounded: at most sixteen, so a pathological line costs nothing.
fn parse_opts(s: &str) -> std::collections::BTreeMap<String, String> {
    s.split_whitespace()
        .filter_map(|w| {
            w.split_once('=')
                .map(|(k, v)| (k.to_ascii_lowercase(), v.to_string()))
                .or_else(|| Some((w.to_ascii_lowercase(), String::new())))
        })
        .take(16)
        .collect()
}
