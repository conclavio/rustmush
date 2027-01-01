//! **The order contract** (doc 39 cut IN.3, §4.12; Q-39-7, Q-39-28, Q-39-29, Q-39-30): `+works`
//! and `+yard` front `@wo` at a port's works or yard, the way `+bay` fronts the bay.
//!
//! - **Quoted** — `+works/quote <recipe> [qty]`: the bill, the days, the fee and the booking fee
//!   from the recipe and the facility's `FacilityCostDef`; nothing is held.
//! - **Booked** — `+works/order <recipe> [qty][=<org>]`: an **escrow** endpoint for the order (a
//!   vault of the requester's on a crate of its own in the facility, so one vault a backing
//!   holds), the **booking fee** (one slot-day) held on the payer's account, and one `@wo/draft`
//!   whose source and destination are the escrow. The contract records the requester, the payer
//!   and the beneficiary (Q-39-30): the requester pays, and the beneficiary is the requester
//!   unless an officer names their organization.
//! - **Supplied** — `+works/deliver <order>=<good> <qty>` from the requester's hold docked at the
//!   port, in as many deliveries as the bill takes (one goods move a delivery, this module's
//!   `tacsim_works` act); for a house order, from the house's stores.
//! - **Running** — the arm's submit (§4.12: "on the fire after the bill is covered"), in booking
//!   order while the facility has a slot free, so two orders for one slot queue. The provider
//!   stamps the materials and the slot at the order's duration plus the TTL and holds
//!   `fee(order)`.
//! - **AwaitingDelivery → Delivered** — the arm delivers on its next fire, a player's order
//!   included, so nothing waits on a hand; the output lands in the escrow.
//! - **Collected** — `+works/collect <order>`: the escrow's goods and lots into the requester's
//!   docked hold (a house order's into its stores, by the arm). After 28 IC days uncollected, one
//!   slot-day a day of storage is charged until the account runs dry, when the facility takes
//!   the goods into its stores.
//! - **Cancelled** — `+works/cancel <order>`, the requester's alone (the facility cancels only an
//!   unfunded order): the booking fee forfeit, and from Running the elapsed work units' fee too
//!   (`mush_industry::money::cancel_forfeit_minor`), the whole bill back to the hold; refused
//!   past half the work units and once the work is done (`mush_industry::provider::cancel_cutoff`).
//!
//! The contract is a `tacsim:works:{id}` document (the order's number is its escrow vault's);
//! the one goods move a step owes is an authoritative act under the contract's ledger ordinal
//! (`tacsim.works_ledger`), the bay act's shape: the command or the arm records it, the offer
//! projects it from the record, the prepare moves the goods once, and the tick settles it.

use std::cell::Cell;
use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::{
    ActionErrorCode, ActionInvocation, ActionProvider, ActionTxn, AuthoritativeActionOutput,
    CanonicalId, CmdError, Ctx, DefinitionDescriptor, DefinitionId, DefinitionKind, DefinitionRef,
    ModError, ModuleActionStateReadError, ObjId, PerceivedRef, ProjectedParameter,
    ProjectedParameterKind, ProjectedParameterSchema, ProjectedTargetSchema, ProviderOfferDraft,
    Registrar, RevisionSet, RulesValue, StateFamilyHandle, StateFamilyPage, SubjectKey, World,
};
use mush_economy::{AccountId, AccountStatus, Amount, CustodyRef, EconomyStore, VaultId};
use mush_industry::{
    FacilityRecord, IndustryHandles, IndustryVerb, OreDepositId, RecipeAuthority, RunState,
    WorkOrder, WorkOrderId, WorkOrderState,
};
use mush_inventory::record::EndpointRef;
use mush_inventory::{InventoryFamilies, Lot, LotId};
use mush_market::{CapacityPlan, CapacityProvider, CapacityRefusal, Presence, VenueGate};
use mush_org::PrincipalId;
use serde::{Deserialize, Serialize};
use serde_json::{Map, Value, json};
use smol_str::SmolStr;

use crate::port::coop::{money_minor, say};
use crate::port::market::{PortCapacity, PortVenueGate};
use crate::port::pools::{Bought, BuyError, Purchase, Wait};
use crate::port_tick::{Reads, port_error};
use crate::services::haul;
use crate::store::TacsimStore;

/// The contract documents' key prefix: `tacsim:works:{id}`.
pub const WORKS_PREFIX: &str = "tacsim:works:";
/// The goods move's action.
pub const WORKS_ACTION: &str = "tacsim_works";
/// Its outcome.
pub const WORKS_OUTCOME: &str = "tacsim_works_result";
/// The contracts' ledger family: the last landed act a contract.
pub const WORKS_FAMILY: &str = "tacsim.works_ledger";
/// The capability a works' facility carries.
pub const WORKS_CAPABILITY: &str = "tacsim.works";
/// The capability a yard's facility carries.
pub const YARD_CAPABILITY: &str = "tacsim.yard";
/// **The heavy yard's capability** (doc 48 unit PL.6, Q-48-25): every hull recipe but the light
/// ones (the Dray, the Dray-P, the prospector, the escort, the tender and the wrecker) requires it
/// beside [`YARD_CAPABILITY`]. Stickney's yard holds it and Ceres's does not, so Ceres builds the
/// light hulls and Stickney all of them.
pub const YARD_HEAVY_CAPABILITY: &str = "tacsim.yard.heavy";
/// IC seconds an uncollected delivery waits before storage is charged (§4.12: 28 IC days).
pub const STORAGE_GRACE_SECS: i64 = 28 * 86_400;
/// IC seconds a storage day.
pub const DAY_SECS: i64 = 86_400;
/// Tries an owed move is resubmitted before the arm gives it up and tells the requester.
pub const MAX_TRIES: u8 = 4;
/// Fires a booked contract waits for its draft to land before it is closed unbound.
pub const MAX_UNBOUND_FIRES: u8 = 8;
/// Lines a bill may carry (`mush_industry::MAX_WORK_ORDER_INPUTS`).
pub const MAX_BILL_LINES: usize = 10;
/// Lots one move may carry.
pub const MAX_MOVE_LOTS: usize = 32;
/// **Open works/yard contracts one actor may hold at once** (security hardening HIGH-51): prevents
/// unbounded escrow `Thing`/`Vault` creation and `WorksContract` spam.
pub const MAX_OPEN_CONTRACTS_PER_ACTOR: usize = 16;
/// Owed moves one offer projects.
const MAX_OFFER_ROWS: usize = 16;
/// The most runs of a recipe one order names.
const MAX_RUNS: u32 = 100;
/// Records a page of a typed family reads.
const LOT_PAGE: usize = 256;

/// The usage line.
pub const WORKS_USAGE: &str = "Usage: +works · +works/quote <recipe> [qty] · \
                               +works/order <recipe> [qty][=<org>] · \
                               +works/deliver <order>=<good> <qty>[, ...]|all · +works/buy <order>[=<good>] · \
                               +yard/fund <recipe>=<org> · +works/collect <order> · \
                               +works/cancel <order>";
/// `+works`'s help: a works's fittings and parts. Every line holds the 120-column floor.
pub const WORKS_HELP: &str = concat!(
    "+works                               the works here: what it makes, its slots, your orders.\n",
    "+works/quote <recipe> [qty]          the bill, the days, the fee and the booking fee; nothing is held.\n",
    "+works/order <recipe> [qty][=<org>]  book it: an escrow and the booking fee (one slot-day, forfeit on a cancel).\n",
    "                                     =org:<name> books it for an organization you act for.\n",
    "+works/deliver <order>=<good> <qty>  move bill goods from your docked hold into the escrow (a part as its lots);\n",
    "                                     pass comma-separated items or `=all` to deliver every held shortfall at once.\n",
    "                                     the order starts when the bill is covered.\n",
    "+works/buy <order>[=<good>]          buy the bill's next short line (or that good's) at this port's asks, straight\n",
    "                                     into the escrow from your own account, with no hold. A good stocked with no\n",
    "                                     ask is listed to you first, and you buy again to take it.\n",
    "+works/collect <order>               the output (or a canceled bill) into your docked hold.\n",
    "+works/cancel <order>                before half the work is done: the bill back; the booking fee and the work\n",
    "                                     done so far forfeit.\n",
    "Hulls are ordered at a yard with +yard (help +yard, help works)."
);
/// `+yard`'s help: a yard's hulls, one an order. Every line holds the 120-column floor.
pub const YARD_HELP: &str = concat!(
    "+yard                               the yard here: the hulls it builds, its slots, your orders.\n",
    "+yard/quote <recipe>                the bill (the hull's parts included), the days, the fee and the booking fee.\n",
    "+yard/order <recipe>[=<org>]        book one hull: an escrow and the booking fee (one slot-day, forfeit on a\n",
    "                                    cancel). =org:<name> books her for an organization you act for.\n",
    "+yard/deliver <order>=<good> <qty>  move bill goods from your docked hold into the escrow (a part as its lots);\n",
    "                                    pass comma-separated items or `=all` to deliver every held shortfall at once.\n",
    "                                    the work starts when the bill is covered.\n",
    "+yard/buy <order>[=<good>]          buy the bill's next short line (or that good's) at this port's asks, straight\n",
    "                                    into the escrow from your own account. A yard part is listed to you first,\n",
    "                                    and you buy again to take it.\n",
    "+yard/collect <order>               the hull's commission: she is handed over docked here (a ship) or on the\n",
    "                                    workshop floor (a rig), titled to you or your organization, her magazines\n",
    "                                    empty. A canceled order's bill comes back into your docked hold.\n",
    "+yard/cancel <order>                before half the work is done: the bill back; the booking fee and the work\n",
    "                                    done so far forfeit.\n",
    "+yard/fund <recipe>=<org>           at Stickney's yard only: an officer who may spend the organization's treasury\n",
    "                                    orders a hull for it. Its yard agent is funded with the price and buys the\n",
    "                                    bill here; she is handed over docked here, titled to the organization.\n",
    "                                    It is named as org:<name>.\n",
    "A yard builds one hull an order. Asked for a hull it does not build, it names the port whose yard does."
);
/// The switches.
pub const WORKS_SWITCHES: &[&str] = &[
    "quote", "order", "deliver", "buy", "fund", "collect", "cancel",
];

pub const NO_ORDER: &str = "You have no such order here.";
/// An order whose work order, or whose escrow, does not read (B-552): the verb refuses rather
/// than take the goods for missing, which would have a player deliver or buy them twice.
pub const ORDER_DARK: &str = "That order's goods cannot be read right now; nothing changes.";
/// The hold a delivery would come from does not read (B-552).
pub const HOLD_DARK: &str = "That hold cannot be read right now; nothing changes.";
/// What `+works` says of such an order, in place of its state.
pub const STATE_DARK: &str = "its state cannot be read right now";
/// `+works`'s first line when the slot book does not read: `{front}` and `{slots}`.
pub const SLOTS_DARK: &str =
    "The {front} here: {slots} slots; how many are free cannot be read right now.";

// ---- the sentences the bot reads (doc 39 cut IN.5; `mush-bot`'s `lane::works`) ----------------

/// A booking's middle, before the front's word: "Order {n} booked at the works: …".
pub const BOOKED_AT: &str = " booked at the ";
/// The delivery's tell, before the front's word: "Order {n} is delivered at the works: …".
pub const DELIVERED_AT: &str = " is delivered at the ";
/// A delivery into the escrow's tail: "{units} {good} moves into order {n}'s escrow.".
pub const INTO_ESCROW: &str = "'s escrow.";
/// A collection's tail: "Order {n}: {goods} move into your hold.".
pub const INTO_HOLD: &str = " move into your hold.";
/// The quote's fee clause: "…; fee {cr}; booking fee {cr}.".
pub const FEE_CLAUSE: &str = "; fee ";
/// A collection or delivery asked for while the order's last move settles.
pub const SETTLING: &str = "That order is still settling.";
/// **Doc 39 cut IN.11**: `+yard/collect`'s commission, "Order {n}: the yard commissions her as
/// {mark}; …" (the bot's reader holds to it).
pub const COMMISSIONS_AS: &str = ": the yard commissions her as ";

// ---- doc 48 unit PL.5 (Q-48-28): buying straight into an escrow ------------------------------

/// `+works/buy`'s purchase on the board: `{qty}`, `{good}`, `{seller}`, `{price}` a unit, `{n}`.
pub const BOUGHT_INTO: &str =
    "You buy {qty} {good} from {seller} at {price} each for order {n}; it lands as it settles.";
/// `+works/buy` when the port's clerk lists the buyer a private ask first.
pub const LISTED_TO_YOU: &str =
    "{seller} lists you {qty} {good} at {price} each for order {n}; buy again to take it.";
/// `+works/buy` while the buyer's last purchase is on the board.
pub const BUY_ON_BOARD: &str = "Your last purchase is still settling; buy again in a moment.";
/// `+works/buy` while the market or the port's clerk is busy.
pub const BUY_BUSY: &str = "The market here is busy; buy again in a moment.";
/// `+works/buy` while a good's ask is not listed or its pool is being drawn, `{good}`.
pub const BUY_POOL: &str = "No {good} is free to buy here just now; buy again in a moment.";
/// `+works/buy` while another buyer's private ask holds the pool, `{good}`.
pub const BUY_HELD: &str = "The {good} here is held for another buyer; buy again in a few minutes.";
/// `+works/buy` on a covered bill, `{n}`.
pub const BILL_COVERED: &str = "Order {n}'s bill is covered.";
/// `+works/buy` for a good nobody at the port sells, or a part the yard's stores lack, `{good}`.
pub const NO_SELLER: &str = "No one at this port sells you {good} for that order.";
/// `+yard/fund`'s first line: `{org}`, `{recipe}`, `{price}`.
pub const FUNDS_A: &str =
    "{org} orders a {recipe} at the yard for {price}, paid from its treasury.";
/// `+yard/fund`'s second line: `{org}`, `{days}`.
pub const AGENT_BUYS: &str = "Its yard agent buys the bill here; she is handed over docked here, \
                              titled to {org}, in about {days} IC days.";
/// `+yard/fund` away from the yard the houses order at.
pub const FUND_YARD_ONLY: &str = "Only Stickney's yard takes an organization's order.";
/// **A hull this yard does not build** (doc 48 unit PL.6): `{recipe}` the recipe, `{port}` the
/// port whose yard builds it.
pub const BUILT_ELSEWHERE: &str = "The yard here does not build a {recipe}; order it at {port}.";

// ---- the records --------------------------------------------------------------------------

/// **Which front** an order was booked through.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Front {
    /// A works: fittings and part recipes.
    Works,
    /// A yard: hull recipes (IN.9's row authors the yard).
    Yard,
}

impl Front {
    /// The verb.
    #[must_use]
    pub const fn verb(self) -> &'static str {
        match self {
            Self::Works => "+works",
            Self::Yard => "+yard",
        }
    }
    /// The facility's word.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Self::Works => "works",
            Self::Yard => "yard",
        }
    }
    /// The capability the facility carries.
    #[must_use]
    pub const fn capability(self) -> &'static str {
        match self {
            Self::Works => WORKS_CAPABILITY,
            Self::Yard => YARD_CAPABILITY,
        }
    }
}

/// **How a contract closed.**
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Close {
    /// The goods went to the requester's hold (a house order's to its stores).
    Collected,
    /// Cancelled, and the escrow's contents returned.
    Cancelled,
    /// Storage went unpaid; the facility took the goods.
    Seized,
    /// The draft never landed, or the order failed; the escrow's contents returned.
    Failed,
}

/// One bill line: a good and its units.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Goods {
    /// The good.
    pub good: CanonicalId,
    /// Its units (the goods table's measure: tonnes for bulk, each for a part).
    pub units: u64,
}

/// **What a landed move settles.**
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Then {
    /// A delivery into the escrow: nothing more.
    Supplied,
    /// The collection: the contract closes `Collected`.
    Collected,
    /// The bill returned after a cancel or a failure: it closes as its WO ended.
    Returned,
    /// Storage unpaid: the facility's stores take the goods, and it closes `Seized`.
    Seized,
    /// **Doc 39 cut IN.9 (§4.13)**: a yard order's kit and part lots **consumed** in the escrow
    /// (never moved), the commission's first half; it closes `Collected` and the commission
    /// (`crate::port::commission`) lays the hull up.
    Commissioned,
    /// **Doc 39 cut IN.5** (§4.3's `output_lots: pooled`): the delivery's bulk lot dissolved into
    /// the escrow's pool where it lies, the arm's act on the fire after the delivery, so the
    /// collection moves pools. Nothing more.
    Pooled,
    /// **Security hardening CRIT-20**: lock delivered/bought design-part lots inside a yard
    /// escrow under `tacsim.works/{contract}` so they cannot be withdrawn before commissioning.
    Held,
}

/// **One goods move a contract owes** — the bay's `OwedAct` shape: the act ordinal (the ledger's
/// next), the actor it is submitted as, the endpoints and what moves.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorksAct {
    /// The ledger ordinal it lands as.
    pub act: u32,
    /// Who submits it.
    pub by: ObjId,
    /// The vault it moves from.
    pub from: u64,
    /// The vault it moves to.
    pub to: u64,
    /// Pool goods moved.
    pub goods: Vec<Goods>,
    /// Lots moved whole; a bulk lot is dissolved into the destination's pool.
    pub lots: Vec<LotId>,
    /// What landing it settles.
    pub then: Then,
    /// Submissions so far.
    pub tries: u8,
}

impl WorksAct {
    /// Bounds.
    ///
    /// # Errors
    ///
    /// A sentence naming what is wrong.
    pub fn check(&self) -> Result<(), String> {
        if self.then == Then::Commissioned {
            // The consumption names the escrow twice and lots only.
            if self.act == 0
                || self.from != self.to
                || !self.goods.is_empty()
                || self.lots.is_empty()
                || self.lots.len() > MAX_MOVE_LOTS
            {
                return Err("a commission consumes lots in one escrow".into());
            }
            return Ok(());
        }
        // Doc 39 cut IN.5 / CRIT-20: a pooling or lot-holding act names one endpoint, its lots and
        // no pool goods.
        let in_place = matches!(self.then, Then::Pooled | Then::Held);
        if in_place && (self.from != self.to || !self.goods.is_empty() || self.lots.is_empty()) {
            return Err("an in-place escrow act names one endpoint and the lots it touches".into());
        }
        if self.act == 0
            || (self.from == self.to && !in_place)
            || self.goods.len() > MAX_BILL_LINES
            || self.lots.len() > MAX_MOVE_LOTS
            || (self.goods.is_empty() && self.lots.is_empty())
            || self.goods.iter().any(|g| g.units == 0)
        {
            return Err("a works move names a landed ordinal, two endpoints and something".into());
        }
        Ok(())
    }
}

/// **One order contract** (`tacsim:works:{id}`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorksContract {
    /// The order's number: its escrow vault's id.
    pub id: u64,
    /// The front it was booked through.
    pub front: Front,
    /// The facility.
    pub facility: ObjId,
    /// The escrow's crate (the vault's backing).
    pub escrow_crate: ObjId,
    /// The character who booked it.
    pub requester: ObjId,
    /// Who pays (the budget account's owner).
    pub payer: PrincipalId,
    /// Who the output is for.
    pub beneficiary: PrincipalId,
    /// The budget account the fee and the booking are held on.
    pub account: u64,
    /// A house order: the facility's owner orders from its own stores (Q-39-7).
    pub house: bool,
    /// The recipe's pack.
    pub pack: CanonicalId,
    /// Its version.
    pub version: u32,
    /// The recipe.
    pub recipe: CanonicalId,
    /// How many.
    pub quantity: u32,
    /// The bill: every input line times the quantity.
    pub bill: Vec<Goods>,
    /// The work units (the days are these over 24).
    pub work_units: u64,
    /// When it was booked, IC seconds (the queue's order).
    pub booked_ic: i64,
    /// The booking fee held, minor units (0 for a house order).
    pub booking_minor: u64,
    /// The work order, once its draft landed.
    pub order: Option<u64>,
    /// Fires spent waiting for the draft.
    pub unbound: u8,
    /// When the output landed in the escrow, IC seconds.
    pub delivered_ic: Option<i64>,
    /// Storage days charged.
    pub storage_days: u32,
    /// The landed act ordinal (the ledger's, mirrored).
    pub acts: u32,
    /// The move owed, if any.
    pub owed: Option<WorksAct>,
    /// How it closed.
    pub closed: Option<Close>,
    /// **Doc 48 §4.3** (the second review, doc 48b): the facility re-termed after the booking,
    /// so the arm cancelled the order at its submit rather than charge terms nobody quoted. Its
    /// booking fee comes back rather than being forfeit.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub stale: bool,
    /// **The fee pinned at booking** (doc 48 unit PL.9, Q-48-53): the facility's fee for the
    /// order's work units when it was booked, minor units; `None` at a facility no cost model
    /// prices. At the submit the arm cancels the order if the live fee has risen past it
    /// ([`fee_risen`]).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub fee_minor: Option<u64>,
}

/// **Whether the facility's fee for `c` has risen since its booking** (doc 48 unit PL.9,
/// Q-48-53): the live fee for its work units against the fee pinned at booking. A fee where none
/// was pinned has risen; a fee that held or fell has not, and is charged as it stands.
#[must_use]
pub fn fee_risen(facility: &FacilityRecord, c: &WorksContract) -> bool {
    match (c.fee_minor, facility.fee_minor(c.work_units)) {
        (Some(pinned), Some(live)) => live > pinned,
        (None, Some(_)) => true,
        (_, None) => false,
    }
}

impl WorksContract {
    /// Bounds.
    ///
    /// # Errors
    ///
    /// A sentence naming what is wrong.
    pub fn check(&self) -> Result<(), String> {
        if self.bill.is_empty() || self.bill.len() > MAX_BILL_LINES || self.quantity == 0 {
            return Err("a contract carries one to ten bill lines and a quantity".into());
        }
        if let Some(owed) = &self.owed {
            owed.check()?;
        }
        Ok(())
    }

    /// The escrow endpoint.
    #[must_use]
    pub const fn escrow(&self) -> EndpointRef {
        EndpointRef(VaultId(self.id))
    }

    /// The document key.
    #[must_use]
    pub fn key(&self) -> String {
        works_key(self.id)
    }
}

/// One contract's ledger: the last landed move.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorksLedger {
    /// The contract: the key.
    pub contract: u64,
    /// The last landed act.
    pub acts: u32,
}

/// The document key of contract `id`.
#[must_use]
pub fn works_key(id: u64) -> String {
    format!("{WORKS_PREFIX}{id}")
}

/// A stored contract: read, or unreadable (which holds it until staff repair the document).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum WorksState {
    /// The record.
    Present(Box<WorksContract>),
    /// The document would not read.
    Unreadable(DarkContract),
}

/// **What an unreadable contract still names**, each field as far as its document could be read,
/// so that the one who booked it is told so and nobody else is.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct DarkContract {
    /// Who booked it.
    pub requester: Option<ObjId>,
    /// Whom it is for.
    pub beneficiary: Option<PrincipalId>,
    /// Where.
    pub facility: Option<ObjId>,
    /// Whether it says how it closed.
    pub closed: bool,
}

impl DarkContract {
    /// What `body` still names.
    pub(crate) fn of(body: &Value) -> Self {
        fn field<T: serde::de::DeserializeOwned>(body: &Value, name: &str) -> Option<T> {
            serde_json::from_value(body.get(name)?.clone()).ok()
        }
        Self {
            requester: field(body, "requester"),
            beneficiary: field(body, "beneficiary"),
            facility: field(body, "facility"),
            closed: field::<Close>(body, "closed").is_some(),
        }
    }

    /// Whether this may be an open order at `facility`: nothing it still says rules that out.
    fn may_be_open_at(&self, facility: ObjId) -> bool {
        !self.closed && self.facility.is_none_or(|at| at == facility)
    }
}

// ---- the store ------------------------------------------------------------------------------

/// **Whether `vault` is a works or yard order escrow** (CRIT-20): true for any contract
/// recorded in [`TacsimStore`], whether open, closed, or unreadable, so players cannot trade
/// from or `@inv/move` into/out of order escrows directly.
#[must_use]
pub(crate) fn is_works_escrow(w: &World, vault: VaultId) -> bool {
    w.module_state::<TacsimStore>()
        .is_some_and(|store| store.works_contract(vault.0).is_some())
}

thread_local! {
    /// Active `(actor, escrow_contract_id)` authorized inside `port::pools::buy_into` (CRIT-20).
    static ESCROW_BUY: Cell<Option<(ObjId, u64)>> = const { Cell::new(None) };
}

/// Scoped RAII guard authorizing `port::pools`'s legitimate `+works/buy` / `+yard/buy` / house
/// purchase into a single open works escrow at its facility's port venue (CRIT-20).
#[derive(Debug)]
pub(crate) struct EscrowBuyScope(Option<(ObjId, u64)>);

impl Drop for EscrowBuyScope {
    fn drop(&mut self) {
        ESCROW_BUY.with(|cell| cell.set(self.0));
    }
}

/// Authorize `actor` to accept one market ask directly into `escrow` for the lifetime of the
/// returned scope guard (CRIT-20).
#[must_use]
pub(crate) fn allow_escrow_buy(actor: ObjId, escrow: u64) -> EscrowBuyScope {
    let previous = ESCROW_BUY.with(|cell| cell.replace(Some((actor, escrow))));
    EscrowBuyScope(previous)
}

/// Whether `vault` is an open works/yard contract escrow whose facility stands at `venue`.
fn escrow_at_venue(w: &World, venue: &mush_market::MarketId, vault: VaultId) -> bool {
    matches!(open_contract(w, vault.0), Ok(Some(c)) if stands_at(w, &c, venue.as_str()))
}

/// Whether the facility of `c` stands at the port whose venue is `venue`.
fn stands_at(w: &World, c: &WorksContract, venue: &str) -> bool {
    facility_record(w, c.facility)
        .and_then(|facility| port_of(w, &facility))
        .and_then(|entry| port_def(w, &entry))
        .is_some_and(|def| def.venue.as_str() == venue)
}

/// **The orders of `recipe` that `actor` booked for themselves at the works of the port `venue` since
/// `since_ic`**, by number, the open ones first and then the closed ones. One for an organization is not
/// one, and neither is a yard's.
pub(crate) fn own_orders<'w>(
    w: &'w World,
    actor: ObjId,
    venue: &str,
    recipe: &str,
    since_ic: i64,
) -> Vec<&'w WorksContract> {
    let party = PrincipalId::Object(actor);
    w.module_state::<TacsimStore>()
        .into_iter()
        .flat_map(|store| store.works.of(&party, true))
        .filter(|c| {
            c.front == Front::Works
                && c.requester == actor
                && c.beneficiary == party
                && c.recipe.as_str() == recipe
                && c.booked_ic >= since_ic
                && stands_at(w, c, venue)
        })
        .collect()
}

/// Whether `PortVenueGate::admit` permits `actor` to target works escrow `vault` at `venue`
/// (true ONLY inside [`allow_escrow_buy`] for an open contract at that exact port venue).
#[must_use]
pub(crate) fn escrow_buy_allowed(
    w: &World,
    actor: ObjId,
    venue: &mush_market::MarketId,
    vault: VaultId,
) -> bool {
    ESCROW_BUY.with(|cell| cell.get() == Some((actor, vault.0))) && escrow_at_venue(w, venue, vault)
}

/// Whether `PortVenueGate::receives_at` permits delivery into works escrow `vault` at `venue`
/// (true ONLY inside [`allow_escrow_buy`] for an open contract at that exact port venue).
#[must_use]
pub(crate) fn escrow_buy_allowed_at_venue(
    w: &World,
    venue: &mush_market::MarketId,
    vault: VaultId,
) -> bool {
    ESCROW_BUY.with(|cell| cell.get().is_some_and(|(_, id)| id == vault.0))
        && escrow_at_venue(w, venue, vault)
}

/// The `LotHold` holder tag for design-part lots locked inside contract `contract`'s escrow
/// (CRIT-20).
#[must_use]
pub(crate) fn works_lot_holder(contract: u64) -> String {
    format!("tacsim.works/{contract}")
}

/// Install a contract and queue its document.
pub(crate) fn put(ctx: &mut Ctx<'_>, contract: &WorksContract) {
    crate::store::put_works(ctx, contract);
}

/// Every open order, by number.
fn open_contracts(w: &World) -> impl Iterator<Item = &WorksContract> {
    w.module_state::<TacsimStore>()
        .into_iter()
        .flat_map(|store| store.works.open())
}

/// The open orders that `actor` booked, by number. An order that somebody else booked for an
/// organization of theirs is not one.
fn open_booked_by(w: &World, actor: ObjId) -> impl Iterator<Item = &WorksContract> {
    let party = PrincipalId::Object(actor);
    w.module_state::<TacsimStore>()
        .into_iter()
        .flat_map(move |store| store.works.of(&party, false))
        .filter(move |c| c.requester == actor)
}

pub(crate) fn contract(w: &World, id: u64) -> Option<WorksContract> {
    match w.module_state::<TacsimStore>()?.works_contract(id)? {
        WorksState::Present(c) => Some((**c).clone()),
        WorksState::Unreadable(_) => None,
    }
}

/// **Whether `actor` may bring goods to `c` and collect it** (Q-39-30): the one who booked it, and
/// one who acts for whom it is for. A cancel and a purchase are the requester's alone.
fn may_handle(w: &World, actor: ObjId, c: &WorksContract) -> bool {
    c.requester == actor || mush_economy::acts_for(w, actor, &c.beneficiary)
}

/// **How many open orders `actor` booked**: what [`MAX_OPEN_CONTRACTS_PER_ACTOR`] caps.
pub(crate) fn open_orders_of(w: &World, actor: ObjId) -> usize {
    open_booked_by(w, actor).count()
}

/// **The orders of `actor` whose own contract does not read** (B-552), by number, those that say
/// they are closed included. One that names neither its requester nor its beneficiary is nobody's
/// here: only the log at the boot tells of it.
fn dark_contracts(w: &World, actor: ObjId) -> Vec<(u64, &DarkContract)> {
    w.module_state::<TacsimStore>()
        .into_iter()
        .flat_map(|store| store.works.dark())
        .filter(|(_, dark)| {
            dark.requester == Some(actor)
                || dark.beneficiary.as_ref().is_some_and(|whom| {
                    matches!(whom, PrincipalId::Organization(_))
                        && mush_economy::acts_for(w, actor, whom)
                })
        })
        .collect()
}

// ---- reads ----------------------------------------------------------------------------------

pub(crate) fn handles(w: &World) -> Option<(mush_industry::IndustryFamilies, InventoryFamilies)> {
    let industry = w.module_state::<IndustryHandles>()?.0.clone();
    let inventory = industry.inventory.clone();
    Some((industry, inventory))
}

/// **A record that does not read** (B-552): the cause goes to the log for staff, and `line` is
/// what the player is told. Nothing here ever takes it for an empty escrow or a free slot.
fn unread(line: &str, cause: &impl std::fmt::Display) -> String {
    tracing::warn!(%cause, "tacsim: a works record cannot be read");
    line.to_owned()
}

/// A work order by its number, `None` when there is none.
///
/// # Errors
///
/// The record does not read.
fn work_order(ctx: &impl Reads, id: u64) -> Result<Option<WorkOrder>, String> {
    let (industry, _) =
        handles(ctx.world()).ok_or_else(|| unread(ORDER_DARK, &"no industry cell"))?;
    ctx.record(&industry.work_orders, &WorkOrderId(id))
        .map(|order| order.cloned())
        .map_err(|error| unread(ORDER_DARK, &error))
}

/// The work order a contract is bound to, `None` before its draft lands.
///
/// # Errors
///
/// As [`work_order`]'s.
pub(crate) fn bound_order(
    ctx: &impl Reads,
    c: &WorksContract,
) -> Result<Option<WorkOrder>, String> {
    c.order.map_or(Ok(None), |id| work_order(ctx, id))
}

pub(crate) fn facility_record(w: &World, facility: ObjId) -> Option<FacilityRecord> {
    w.module_state::<mush_industry::IndustryStore>()?
        .facility(facility)
        .cloned()
}

/// **Slots free at `facility` now** (the capacity book's own count, as `@facility/show` reads
/// it): the one rule `+works`, the arm and `port.industry` share.
/// A facility nobody has booked at has no pair yet, so every slot is free; a quarantined one
/// takes no order, so none is.
///
/// # Errors
///
/// Half a pair, a pair that disagrees with itself, or a refused read (B-552): the count is not
/// known, and neither "all" nor "none" stands in for it.
pub(crate) fn slots_free(ctx: &impl Reads, facility: &FacilityRecord) -> Result<u64, String> {
    slots_of(ctx, facility).inspect_err(|error| {
        tracing::warn!(facility = facility.object().0, %error, "tacsim: a slot book cannot be read");
    })
}

fn slots_of(ctx: &impl Reads, facility: &FacilityRecord) -> Result<u64, String> {
    let (industry, _) = handles(ctx.world()).ok_or("no industry cell")?;
    if ctx
        .world()
        .module_state::<mush_industry::IndustryStore>()
        .is_some_and(|store| store.is_facility_quarantined(facility.object()))
    {
        return Ok(0);
    }
    let key = mush_industry::facility_capacity_key(facility.object())
        .map_err(|error| error.to_string())?;
    let scalar = ctx
        .record(&industry.facility_slots, &key)
        .map_err(|error| error.to_string())?;
    let book = ctx
        .record(&industry.facility_books, &key)
        .map_err(|error| error.to_string())?;
    match (scalar, book) {
        (Some(scalar), Some(book)) => book
            .checked_available(*scalar)
            .map_err(|error| error.to_string()),
        (None, None) => Ok(u64::from(facility.maximum_slots())),
        _ => Err("half of the slot book is missing".to_owned()),
    }
}

/// The units of `good` in a contract's escrow.
///
/// # Errors
///
/// The pool does not read; never 0 (B-552).
pub(crate) fn escrow_units(
    ctx: &impl Reads,
    c: &WorksContract,
    good: &CanonicalId,
) -> Result<u64, String> {
    ctx.pool(c.escrow(), good)
        .map_err(|error| unread(ORDER_DARK, &format!("{error:?}")))
}

/// The units of `good` in the hold a delivery comes from.
fn carried_units(ctx: &impl Reads, hold: EndpointRef, good: &CanonicalId) -> Result<u64, String> {
    ctx.pool(hold, good)
        .map_err(|error| unread(HOLD_DARK, &format!("{error:?}")))
}

/// Where a front is served: the port's entry in the lane pack, and the facility there.
pub(crate) type Desk = (CanonicalId, FacilityRecord);

/// **The front's facility at the actor's port**: the port whose rooms hold the actor, and the
/// facility there carrying the front's capability.
///
/// # Errors
///
/// The sentence for a port, or no port, that has none.
pub(crate) fn here(w: &World, actor: ObjId, front: Front) -> Result<Desk, String> {
    let room = w
        .get(actor)
        .and_then(|o| o.location)
        .ok_or_else(|| format!("There is no {} here.", front.word()))?;
    let capability =
        CanonicalId::new(front.capability()).map_err(|_| "The front is misconfigured.")?;
    for (entry, def, _) in crate::port::market::ports(w) {
        let rooms = crate::port::market::port_rooms(w, def);
        if !rooms.contains(&room) {
            continue;
        }
        // Doc 39 cut IN.5: the lane's works row is a room of the port (its spine, at both
        // stations), which is the facility itself.
        // Doc 39 cut IN.9: and the yard's row the same way.
        let authored = crate::port::plant::block_room(w, &entry, def, front.word())
            .ok()
            .flatten();
        let found = w
            .module_state::<mush_industry::IndustryStore>()
            .into_iter()
            .flat_map(|store| store.facilities())
            .find(|f| {
                f.capabilities().contains(&capability)
                    && (Some(f.object()) == authored
                        || w.get(f.object())
                            .and_then(|o| o.location)
                            .is_some_and(|at| rooms.contains(&at)))
            })
            .cloned();
        if let Some(found) = found {
            return Ok((entry, found));
        }
    }
    Err(format!("There is no {} at this port.", front.word()))
}

fn port_def<'a>(w: &'a World, entry: &CanonicalId) -> Option<&'a crate::port::def::PortDef> {
    crate::port::market::ports(w)
        .into_iter()
        .find(|(id, _, _)| id == entry)
        .map(|(_, def, _)| def)
}

fn venue_of(def: &crate::port::def::PortDef) -> Option<mush_market::MarketId> {
    mush_market::MarketId::new(def.venue.as_str())
}

/// **The requester's hold docked at the port**, as the market reads it (the charter hull's hold,
/// admitted by the same gate: docked here, no passage filed). `present` asks that the actor
/// stand in the port too.
fn docked_hold(
    w: &World,
    who: ObjId,
    entry: &CanonicalId,
    present: bool,
) -> Result<EndpointRef, String> {
    let def = port_def(w, entry).ok_or("That port is not open.")?;
    let venue = venue_of(def).ok_or("That port has no market.")?;
    let hold = PortVenueGate
        .endpoint_for(w, who, &venue, Presence::Here)
        .ok_or("You have no ship's hold docked here.")?;
    let presence = if present {
        Presence::Here
    } else {
        Presence::Ship(
            crate::port::coop::helm_of(w, who)
                .map(|h| h.hull)
                .ok_or("You have no ship's hold docked here.")?,
        )
    };
    PortVenueGate
        .admit(w, who, &venue, Some(hold), presence)
        .map_err(|refusal| refusal.line)?;
    Ok(hold)
}

/// **The facility's stores**: the vault on the facility object itself, owned by its owner —
/// found, or opened on first need (a house order's source and sink; a seizure's destination).
pub(crate) fn stores(ctx: &mut Ctx<'_>, facility: &FacilityRecord) -> Result<VaultId, String> {
    if let Some(vault) = crate::port::facility_sale::stores_of(ctx.w, facility.object()) {
        return Ok(vault);
    }
    // Doc 48 cut EX.3: in the operator's root scope, so the port's clerk, whose
    // `vault.withdraw` grant there stocks the operator's storefront, may take a purchase into
    // the stores on the board.
    let scope = match facility.owner() {
        PrincipalId::Organization(org) => ctx.w.module_state::<TacsimStore>().and_then(|store| {
            store
                .port_maps()
                .flat_map(|map| map.orgs.values())
                .find(|row| row.org == org.0)
                .map(|row| mush_org::OrgScopeId(row.root_scope))
        }),
        _ => None,
    };
    let id = crate::port::apply::alloc_vault_id(ctx)?;
    mush_economy::create_vault(
        ctx,
        mush_economy::Vault {
            id,
            owner: facility.owner().clone(),
            scope,
            name: SmolStr::new("Works stores"),
            backing: CustodyRef::Container(facility.object()),
            status: mush_economy::VaultStatus::Active,
            revision: 1,
        },
    );
    Ok(id)
}

/// **Every record of a family**, handed to `each` page by page until it answers one. There is no
/// cap on the pages: a caller closes an order over what the walk did not find, so a walk that
/// stopped early would lose the goods. Each page starts after the last, so it ends.
///
/// # Errors
///
/// A page does not read (B-552). What was read before it is not the whole.
fn walk<'a, V: 'a, T>(
    mut page: impl FnMut(Option<&str>) -> Result<StateFamilyPage<'a, V>, ModuleActionStateReadError>,
    mut each: impl FnMut(&'a V) -> Option<T>,
) -> Result<Option<T>, String> {
    let mut cursor: Option<String> = None;
    loop {
        let read = page(cursor.as_deref()).map_err(|error| unread(ORDER_DARK, &error))?;
        if let Some(found) = read.entries().iter().find_map(|entry| each(entry.value())) {
            return Ok(Some(found));
        }
        match read.next_after() {
            Some(next) => cursor = Some(next.to_string()),
            None => return Ok(None),
        }
    }
}

/// The lots standing in some escrows. One that does not read is not in it, and the log says why.
pub(crate) type EscrowLots = BTreeMap<EndpointRef, LotLines>;

/// **The lots in each of `escrows`** (its outputs and any part lot delivered into it), at most
/// `most` each. The inventory's own count of an escrow's lots (`inventory.lot_census`, which each
/// lot verb writes with the lot) is read first, and `indexed` gives as many from its index by
/// place. Where the index is behind the lots are found in one walk of the lot family for all those
/// escrows, which holds every lot in the game and stops when it has them.
fn lots_in_each<'a>(
    escrows: impl IntoIterator<Item = EndpointRef>,
    most: usize,
    mut count: impl FnMut(EndpointRef) -> Result<u32, ModuleActionStateReadError>,
    mut indexed: impl FnMut(EndpointRef, u32) -> Option<Vec<&'a Lot>>,
    page: impl FnMut(Option<&str>) -> Result<StateFamilyPage<'a, Lot>, ModuleActionStateReadError>,
) -> EscrowLots {
    let mut found = EscrowLots::new();
    let mut wanted: BTreeMap<EndpointRef, usize> = BTreeMap::new();
    let line = |lot: &Lot| (lot.id(), lot.commodity().clone(), lot.quantity());
    for escrow in escrows {
        match count(escrow) {
            Ok(0) => {
                found.insert(escrow, Vec::new());
            }
            Ok(held) => {
                if let Some(lots) = indexed(escrow, held) {
                    let lots = lots.into_iter().take(most).map(line);
                    found.insert(escrow, lots.collect());
                    continue;
                }
                let held = usize::try_from(held).unwrap_or(most);
                wanted.insert(escrow, held.min(most));
            }
            Err(error) => {
                unread(ORDER_DARK, &error);
            }
        }
    }
    if wanted.is_empty() {
        return found;
    }
    let mut standing: EscrowLots = wanted.keys().map(|at| (*at, Vec::new())).collect();
    let read = walk(page, |lot| {
        if let Some(left) = wanted.get_mut(&lot.endpoint())
            && let Some(lots) = standing.get_mut(&lot.endpoint())
        {
            lots.push(line(lot));
            *left -= 1;
            if *left == 0 {
                wanted.remove(&lot.endpoint());
            }
        }
        wanted.is_empty().then_some(())
    });
    if read.is_ok() {
        found.append(&mut standing);
    }
    found
}

/// [`lots_in_each`] of this world, at most a move's worth each.
pub(crate) fn lots_of(
    ctx: &impl Reads,
    escrows: impl IntoIterator<Item = EndpointRef>,
) -> EscrowLots {
    read_lots(ctx, escrows, MAX_MOVE_LOTS)
}

fn read_lots(
    ctx: &impl Reads,
    escrows: impl IntoIterator<Item = EndpointRef>,
    most: usize,
) -> EscrowLots {
    let Some((_, inventory)) = handles(ctx.world()) else {
        unread(ORDER_DARK, &"no inventory cell");
        return EscrowLots::new();
    };
    lots_in_each(
        escrows,
        most,
        |at| {
            let census = ctx.record(&inventory.lot_census, &at)?;
            Ok(census.map_or(0, |count| count.get()))
        },
        |at, count| {
            let get = |lot| ctx.record(&inventory.lots, &lot);
            // A lot that does not read is the walk's to report.
            mush_inventory::indexed_lots_at(ctx.world(), at, count, get)
                .ok()
                .flatten()
        },
        |after| ctx.page(&inventory.lots, after, LOT_PAGE),
    )
}

/// The lots in one escrow, as [`lots_in_each`] reads them.
///
/// # Errors
///
/// The count or the lots do not read (B-552).
pub(crate) fn escrow_lots(ctx: &impl Reads, escrow: EndpointRef) -> Result<LotLines, String> {
    lots_of(ctx, [escrow])
        .remove(&escrow)
        .ok_or_else(|| ORDER_DARK.to_owned())
}

/// **The lots at `place`, in lot order**, as `mush_inventory::lots_at` finds them, for a reader that
/// may be a feed.
///
/// # Errors
///
/// The count or a lot does not read.
pub(crate) fn lots_at<'a>(
    ctx: &'a impl Reads,
    inventory: &InventoryFamilies,
    place: EndpointRef,
) -> Result<Vec<&'a Lot>, String> {
    let count = ctx.record(&inventory.lot_census, &place);
    let count = count.map_err(|error| unread(HOLD_DARK, &error))?;
    let count = count.map_or(0, |count| count.get());
    let get = |lot| ctx.record(&inventory.lots, &lot);
    if let Ok(Some(lots)) = mush_inventory::indexed_lots_at(ctx.world(), place, count, get) {
        return Ok(lots);
    }
    // The index is behind, or a lot of it does not read, which is the walk's to report.
    let mut lots = Vec::new();
    let read = walk(
        |after| ctx.page(&inventory.lots, after, LOT_PAGE),
        |lot: &'a Lot| {
            if lot.endpoint() == place {
                lots.push(lot);
            }
            (lots.len() == count as usize).then_some(())
        },
    );
    read.map_err(|_| HOLD_DARK)?;
    Ok(lots)
}

/// **Every lot standing where a delivery comes from.** The parts that an order wants may lie behind
/// more than a move's worth of others, so the bound of a move is for what is picked of these
/// (B-458).
///
/// # Errors
///
/// The count or the lots do not read.
pub(crate) fn all_lots(ctx: &impl Reads, from: EndpointRef) -> Result<LotLines, String> {
    read_lots(ctx, [from], usize::MAX)
        .remove(&from)
        .ok_or_else(|| HOLD_DARK.to_owned())
}

/// **Every lot of one of `goods` in a hold**, in lot order. However many lots of other goods lie
/// there, they never crowd out the ones asked for.
///
/// # Errors
///
/// The count or the lots do not read.
pub(crate) fn lots_of_goods(
    ctx: &impl Reads,
    hold: EndpointRef,
    goods: &BTreeSet<CanonicalId>,
) -> Result<LotLines, String> {
    let (_, inventory) = handles(ctx.world()).ok_or(HOLD_DARK)?;
    let held = lots_at(ctx, &inventory, hold)?.into_iter();
    Ok(held
        .filter(|lot| goods.contains(lot.commodity()))
        .map(|lot| (lot.id(), lot.commodity().clone(), lot.quantity()))
        .collect())
}

/// **Whether a part lot may go into a build** (doc 38a/b F-07): its provenance reads, it was
/// never fitted, it is not hot, it is intact, and nothing holds it (a listing, a dispute's
/// evidence). The yard builds new hulls of clean, whole parts; a hot, held or damaged lot
/// stays in the hold, so a build never launders it into a clean hull.
fn clean_part(ctx: &impl Reads, lot: LotId) -> bool {
    let whole = matches!(
        crate::port::bay_work::act::provenance(ctx, lot),
        Ok(Some(part)) if part.fitted_into.is_none()
            && !part.is_hot()
            && part.condition == mush_tactics::field_ops::ComponentCondition::Intact
    );
    whole
        && handles(ctx.world()).is_some_and(|(_, inventory)| {
            matches!(ctx.record(&inventory.lot_holds, &lot), Ok(None))
        })
}

/// **Whether a part lot already inside contract `contract`'s escrow may be commissioned**
/// (CRIT-20): if a provenance row exists it must be clean (unfitted, not hot, intact), and the
/// lot must be either unheld or held by this contract's own escrow holder ([`works_lot_holder`]).
/// Player deliveries are already required to carry clean provenance by `+yard/deliver`
/// ([`clean_part`]), while direct player moves/market writes into escrows are refused by
/// `PortMovePolicy` and `PortVenueGate`.
fn clean_escrow_part(ctx: &impl Reads, contract: u64, lot: LotId) -> bool {
    let whole = match crate::port::bay_work::act::provenance(ctx, lot) {
        Ok(Some(part)) => {
            part.fitted_into.is_none()
                && !part.is_hot()
                && part.condition == mush_tactics::field_ops::ComponentCondition::Intact
        }
        Ok(None) => true,
        Err(_) => false,
    };
    let mine = works_lot_holder(contract);
    whole
        && handles(ctx.world()).is_some_and(|(_, inventory)| {
            match ctx.record(&inventory.lot_holds, &lot) {
                Ok(None) => true,
                Ok(Some(hold)) => hold.holder() == mine,
                Err(_) => false,
            }
        })
}

/// **Required design parts for `design`** (CRIT-20), from `crate::port::bill::design_bill`.
fn design_parts_map(w: &World, design: &CanonicalId) -> Option<BTreeMap<CanonicalId, u64>> {
    let store = w.module_state::<TacsimStore>()?;
    let goods = store.goods()?;
    let bill = crate::port::bill::design_bill(store.definitions(), goods, design).ok()?;
    Some(bill.part_lines())
}

fn recipes() -> Arc<dyn RecipeAuthority> {
    Arc::new(crate::composition::industry_recipes::TacsimRecipeAuthority)
}

/// The recipes `facility` runs: `(pack, version, id, pinned)` from the published catalogue,
/// the latest published version of each (doc 39 cut IN.7: a kept world holds the pack's v1
/// beside its v2).
pub(crate) fn menu(
    w: &World,
    facility: &FacilityRecord,
) -> Vec<(mush_industry::RecipeRef, mush_industry::PinnedRecipe)> {
    let mut latest: BTreeMap<
        (CanonicalId, CanonicalId),
        (mush_industry::RecipeRef, mush_industry::PinnedRecipe),
    > = BTreeMap::new();
    for (recipe, pinned) in recipes().catalog(w) {
        let key = (recipe.pack().clone(), recipe.id().clone());
        if latest
            .get(&key)
            .is_none_or(|(held, _)| held.version() < recipe.version())
        {
            latest.insert(key, (recipe, pinned));
        }
    }
    // Doc 48 unit PL.6: the latest version first, then the facility's test, so a recipe whose
    // latest version requires more (a heavy hull at v3) never falls back to an older one.
    latest
        .into_values()
        .filter(|(_, pinned)| facility.offers(pinned.requires()))
        .collect()
}

/// **What `+works` or `+yard` answers for a recipe word its facility does not make**: at a
/// yard, the port whose yard builds it (doc 48 unit PL.6, [`BUILT_ELSEWHERE`]), else the plain
/// refusal.
fn not_made_here(w: &World, front: Front, word: &str) -> String {
    let elsewhere = (front == Front::Yard)
        .then(|| {
            crate::port::market::ports(w)
                .into_iter()
                .find(|(entry, def, _)| {
                    crate::port::plant::block_room(w, entry, def, front.word())
                        .ok()
                        .flatten()
                        .and_then(|room| {
                            w.module_state::<mush_industry::IndustryStore>()?
                                .facility(room)
                                .cloned()
                        })
                        .is_some_and(|yard| find_recipe(w, &yard, word).is_some())
                })
                .map(|(_, def, _)| crate::port::coop::port_name(def))
        })
        .flatten();
    elsewhere.map_or_else(
        || format!("The {} here does not make that.", front.word()),
        |port| {
            BUILT_ELSEWHERE
                .replace("{recipe}", word)
                .replace("{port}", &port)
        },
    )
}

/// **The most runs of `pinned` one order takes at `front`**: one hull at a yard (Astra #3), and at a
/// works [`MAX_RUNS`], or fewer of a recipe that makes parts, since one commission lays them all
/// (doc 39 cut IN.7, §4.11).
pub(crate) fn most_runs(front: Front, pinned: &mush_industry::PinnedRecipe) -> u32 {
    let laid = pinned
        .outputs()
        .iter()
        .filter(|line| crate::port_tick::is_part(line.commodity()))
        .map(mush_industry::RecipeLine::units)
        .max()
        .unwrap_or(0);
    let most = match front {
        Front::Yard => 1,
        Front::Works => MAX_RUNS,
    };
    (crate::port::bay_work::act::MAX_ACT_ROWS as u64)
        .checked_div(laid)
        .and_then(|runs| u32::try_from(runs).ok())
        .map_or(most, |runs| runs.min(most))
}

/// Refuse more runs than [`most_runs`].
fn check_runs(
    front: Front,
    pinned: &mush_industry::PinnedRecipe,
    quantity: u32,
) -> Result<(), String> {
    if quantity > most_runs(front, pinned) {
        return Err(format!(
            "The {} lays at most {} parts an order; order fewer.",
            front.word(),
            crate::port::bay_work::act::MAX_ACT_ROWS
        ));
    }
    Ok(())
}

pub(crate) fn find_recipe(
    w: &World,
    facility: &FacilityRecord,
    word: &str,
) -> Option<(mush_industry::RecipeRef, mush_industry::PinnedRecipe)> {
    menu(w, facility)
        .into_iter()
        .find(|(r, _)| r.id().as_str() == word)
}

pub(crate) fn days_of(units: u64) -> u64 {
    units.div_ceil(mush_industry::cost::WORK_UNITS_PER_DAY)
}

/// A yard or works order's whole bill: the recipe's lines and, for a hull, the design's parts.
pub(crate) fn bill_with_parts(
    w: &World,
    pinned: &mush_industry::PinnedRecipe,
    quantity: u32,
) -> Vec<Goods> {
    let mut bill = bill_of(pinned, quantity);
    bill.extend(design_parts(w, pinned, quantity));
    bill
}

fn bill_of(pinned: &mush_industry::PinnedRecipe, quantity: u32) -> Vec<Goods> {
    pinned
        .inputs()
        .iter()
        .map(|line| Goods {
            good: line.commodity().clone(),
            units: line.units().saturating_mul(u64::from(quantity)),
        })
        .collect()
}

/// **A hull recipe's part lines** (doc 39 cut IN.9): the design its kit builds, one part a slot
/// from the design's bill (`crate::port::bill`), times the quantity. None for a recipe whose
/// output is no kit.
fn design_parts(w: &World, pinned: &mush_industry::PinnedRecipe, quantity: u32) -> Vec<Goods> {
    let Some(design) = pinned
        .outputs()
        .iter()
        .find_map(|line| crate::port::commission::design_of_kit(line.commodity()))
    else {
        return Vec::new();
    };
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let Some(goods) = store.goods() else {
        return Vec::new();
    };
    crate::port::bill::design_bill(store.definitions(), goods, &design)
        .map(|bill| {
            bill.part_lines()
                .into_iter()
                .map(|(good, units)| Goods {
                    good,
                    units: units.saturating_mul(u64::from(quantity)),
                })
                .collect()
        })
        .unwrap_or_default()
}

fn bill_text(bill: &[Goods]) -> String {
    bill.iter()
        .map(|g| format!("{} {}", g.units, g.good.as_str()))
        .collect::<Vec<_>>()
        .join(", ")
}

fn cr(ctx: &Ctx<'_>, minor: u64) -> String {
    money_minor(ctx, i64::try_from(minor).unwrap_or(i64::MAX))
}

// ---- the command ----------------------------------------------------------------------------

/// `+works`.
///
/// # Errors
///
/// The refusal the actor reads.
pub(crate) fn works_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    front_cmd(ctx, Front::Works)
}

/// `+yard`.
///
/// # Errors
///
/// The refusal the actor reads.
pub(crate) fn yard_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    front_cmd(ctx, Front::Yard)
}

fn front_cmd(ctx: &mut Ctx<'_>, front: Front) -> Result<(), CmdError> {
    crate::commands::require_enabled(ctx)?;
    let raw = ctx.args.raw().trim().to_owned();
    let run = |ctx: &mut Ctx<'_>| -> Result<(), String> {
        if ctx.switches.has("quote") {
            return quote(ctx, front, &raw);
        }
        if ctx.switches.has("order") {
            return order(ctx, front, &raw);
        }
        if ctx.switches.has("deliver") {
            return deliver(ctx, front, &raw);
        }
        if ctx.switches.has("buy") {
            return buy(ctx, front, &raw);
        }
        if ctx.switches.has("fund") {
            return fund(ctx, front, &raw);
        }
        if ctx.switches.has("collect") {
            return collect(ctx, front, &raw);
        }
        if ctx.switches.has("cancel") {
            return cancel(ctx, front, &raw);
        }
        show(ctx, front)
    };
    run(ctx).map_err(CmdError::msg)
}

fn show(ctx: &mut Ctx<'_>, front: Front) -> Result<(), String> {
    let (_, facility) = here(ctx.w, ctx.actor, front)?;
    let mut lines = vec![match slots_free(ctx, &facility) {
        Ok(free) => format!(
            "The {} here: {} slots, {free} free.",
            front.word(),
            facility.maximum_slots()
        ),
        Err(_) => SLOTS_DARK
            .replace("{front}", front.word())
            .replace("{slots}", &facility.maximum_slots().to_string()),
    }];
    for (recipe, pinned) in menu(ctx.w, &facility) {
        let units = pinned.work_units();
        lines.push(format!(
            "  {}: {} -> {}, {} IC days.",
            recipe.id().as_str(),
            bill_text(&bill_of(&pinned, 1)),
            pinned
                .outputs()
                .iter()
                .map(|l| format!("{} {}", l.units(), l.commodity().as_str()))
                .collect::<Vec<_>>()
                .join(", "),
            days_of(units)
        ));
    }
    for c in open_booked_by(ctx.w, ctx.actor).filter(|c| c.facility == facility.object()) {
        let order = bound_order(ctx, c);
        let order = order.as_ref().map(Option::as_ref).map_err(drop);
        let state = Phase::of(c, order, || shortfall(ctx, c).map_err(drop))
            .map_or_else(|()| STATE_DARK.to_owned(), |phase| phase.text(ctx.w));
        lines.push(format!(
            "  Order {}: {} x{}, {state}.",
            c.id,
            c.recipe.as_str(),
            c.quantity
        ));
    }
    for (id, dark) in dark_contracts(ctx.w, ctx.actor) {
        if dark.requester == Some(ctx.actor) && dark.may_be_open_at(facility.object()) {
            lines.push(format!("  Order {id}: {STATE_DARK}."));
        }
    }
    for line in lines {
        say(ctx, line);
    }
    Ok(())
}

/// **Where an order stands** (B-561): the one reading that `+works` and `port.industry` both put
/// into words.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) enum Phase {
    /// It waits for its materials: what the escrow is still short of, nothing while the draft has
    /// not landed.
    Booked(Vec<Goods>),
    /// The bill is covered, and it waits for a slot.
    Supplied,
    /// Submitted, and not running yet.
    Starting,
    /// At work: the work units done, and the whole.
    Running(u64, u64),
    /// The work is done, and the output is on its way into the escrow.
    AwaitingDelivery,
    /// The output lies in the escrow.
    Delivered,
    /// Canceled, its bill returned or not.
    Canceled,
    /// It failed, its bill returned or not.
    Failed,
    /// The output was collected.
    Collected,
    /// The facility took the output for its storage.
    Seized,
}

impl Phase {
    /// The phase of `c`, whose work order is `order`. `short` reads what the escrow lacks, and is
    /// asked only of an order that waits for its materials.
    ///
    /// # Errors
    ///
    /// The record that would tell does not read. The contract's own word stands without the others:
    /// that it closed, or that it was delivered.
    pub(crate) fn of(
        c: &WorksContract,
        order: Result<Option<&WorkOrder>, ()>,
        short: impl FnOnce() -> Result<Vec<Goods>, ()>,
    ) -> Result<Self, ()> {
        if let Some(closed) = c.closed {
            return Ok(match closed {
                Close::Collected => Self::Collected,
                Close::Cancelled => Self::Canceled,
                Close::Seized => Self::Seized,
                Close::Failed => Self::Failed,
            });
        }
        let order = match order {
            Ok(Some(order)) => order,
            Ok(None) | Err(_) if c.delivered_ic.is_some() => return Ok(Self::Delivered),
            Ok(None) => return Ok(Self::Booked(Vec::new())),
            Err(()) => return Err(()),
        };
        Ok(match order.state() {
            WorkOrderState::Draft => match short()? {
                short if short.is_empty() => Self::Supplied,
                short => Self::Booked(short),
            },
            WorkOrderState::Ready | WorkOrderState::AwaitingApproval { .. } => Self::Starting,
            WorkOrderState::Running | WorkOrderState::Interrupted { .. } => {
                let (done, total) = worked(c, order);
                Self::Running(done, total)
            }
            WorkOrderState::AwaitingDelivery => Self::AwaitingDelivery,
            WorkOrderState::Completed { .. } => Self::Delivered,
            WorkOrderState::Cancelled => Self::Canceled,
            WorkOrderState::Failed => Self::Failed,
        })
    }

    /// The word of the phase, as `port.industry` sends it.
    pub(crate) const fn word(&self) -> &'static str {
        match self {
            Self::Booked(_) => "booked",
            Self::Supplied => "supplied",
            Self::Starting => "starting",
            Self::Running(..) => "running",
            Self::AwaitingDelivery => "awaiting_delivery",
            Self::Delivered => "delivered",
            Self::Canceled => "canceled",
            Self::Failed => "failed",
            Self::Collected => "collected",
            Self::Seized => "seized",
        }
    }

    /// The phase in words, for people.
    pub(crate) fn text(&self, w: &World) -> String {
        match self {
            Self::Booked(short) if !short.is_empty() => {
                let short = short.iter().map(|g| haul::units_of(w, g.units, &g.good));
                format!("booked, short {}", short.collect::<Vec<_>>().join("; "))
            }
            Self::Supplied => "supplied, waiting for a slot".to_owned(),
            Self::Running(done, total) => format!("running, {done} of {total} work units"),
            Self::AwaitingDelivery => "done, delivering".to_owned(),
            Self::Delivered => "delivered, ready to collect".to_owned(),
            _ => self.word().to_owned(),
        }
    }

    /// **The work units done, and the whole** (B-526). An order that was canceled or failed keeps
    /// what it had done, and nobody knows that while its work `order` does not read.
    pub(crate) fn progress(
        &self,
        c: &WorksContract,
        order: Result<Option<&WorkOrder>, ()>,
    ) -> Option<(u64, u64)> {
        let whole = c.work_units;
        match self {
            Self::Booked(_) | Self::Supplied | Self::Starting => Some((0, whole)),
            Self::Running(done, total) => Some((*done, *total)),
            Self::AwaitingDelivery | Self::Delivered | Self::Collected | Self::Seized => {
                Some((whole, whole))
            }
            Self::Canceled | Self::Failed => {
                let order = order.ok()?;
                Some(order.map_or((0, whole), |order| worked(c, order)))
            }
        }
    }
}

/// The work units that `order` has run, and the whole: none of it before it has a schedule.
fn worked(c: &WorksContract, order: &WorkOrder) -> (u64, u64) {
    order
        .schedule()
        .map_or((0, c.work_units), |s| (s.progress_units(), s.total_units()))
}

/// What the bill of `c` still lacks in the escrow.
///
/// # Errors
///
/// A bill line's pool does not read, so what the order still wants is not known.
pub(crate) fn shortfall(ctx: &impl Reads, c: &WorksContract) -> Result<Vec<Goods>, String> {
    let mut short = Vec::new();
    for line in &c.bill {
        let have = escrow_units(ctx, c, &line.good)?;
        if have < line.units {
            short.push(Goods {
                good: line.good.clone(),
                units: line.units - have,
            });
        }
    }
    Ok(short)
}

/// **Whether `c` still waits for its work to be submitted**: the fee is charged then, and the
/// facility cancels an order whose fee has risen ([`fee_risen`]). After that the fee is settled.
pub(crate) fn awaits_submit(c: &WorksContract, order: Option<&WorkOrder>) -> bool {
    c.closed.is_none() && order.is_none_or(|order| *order.state() == WorkOrderState::Draft)
}

/// **A yard builds one hull an order** (doc 38a/b, Astra #3): a commission hands over one hull
/// from one kit, so `+yard/quote` and `+yard/order` refuse a quantity other than one rather
/// than bill for hulls the yard never builds.
pub const YARD_ONE_HULL: &str = "The yard builds one hull an order; order each on its own.";

/// The quantity as typed: one when none was, and 0, which no order takes, for no number.
fn typed_runs(word: Option<&str>) -> u32 {
    word.map_or(1, |n| n.parse().unwrap_or(0))
}

/// **The recipe `word` at `facility`, for an order of `quantity` runs**: what `/quote` and `/order`
/// both ask first.
///
/// # Errors
///
/// The refusal the actor reads.
fn runs_of(
    w: &World,
    front: Front,
    facility: &FacilityRecord,
    word: &str,
    quantity: u32,
) -> Result<(mush_industry::RecipeRef, mush_industry::PinnedRecipe), String> {
    if !(1..=MAX_RUNS).contains(&quantity) {
        return Err("How many? One to a hundred.".to_owned());
    }
    if front == Front::Yard && quantity != 1 {
        return Err(YARD_ONE_HULL.to_owned());
    }
    let found = find_recipe(w, facility, word).ok_or_else(|| not_made_here(w, front, word))?;
    check_runs(front, &found.1, quantity)?;
    Ok(found)
}

/// **What an order of so many runs takes** (B-531). The days and the fee are rounded once for the
/// whole order, so ten runs are not ten times one.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct RunsQuote {
    /// The whole bill, a hull's parts included, as the order takes it (doc 38a/b F-18(a)).
    pub bill: Vec<Goods>,
    /// The work units.
    pub work_units: u64,
    /// The IC days.
    pub ic_days: u64,
    /// The fee, minor units; none at a facility that no cost model prices.
    pub fee_minor: Option<u64>,
    /// The booking fee held, minor units.
    pub booking_fee_minor: Option<u64>,
}

/// **The quote for `quantity` runs of `word` at `facility`**, for `/quote` and `port.industry`.
///
/// # Errors
///
/// The refusal the actor reads.
pub(crate) fn quote_of(
    w: &World,
    front: Front,
    facility: &FacilityRecord,
    word: &str,
    quantity: u32,
) -> Result<RunsQuote, String> {
    let (_, pinned) = runs_of(w, front, facility, word, quantity)?;
    let work_units = pinned.work_units().saturating_mul(u64::from(quantity));
    Ok(RunsQuote {
        bill: bill_with_parts(w, &pinned, quantity),
        work_units,
        ic_days: days_of(work_units),
        fee_minor: facility.fee_minor(work_units),
        booking_fee_minor: facility.booking_fee_minor(),
    })
}

fn quote(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (_, facility) = here(ctx.w, ctx.actor, front)?;
    let mut words = raw.split_whitespace();
    let word = words.next().ok_or(WORKS_USAGE)?;
    let quantity = typed_runs(words.next());
    let quoted = quote_of(ctx.w, front, &facility, word, quantity)?;
    let fee = |minor: Option<u64>| minor.map_or_else(|| "none".to_owned(), |f| cr(ctx, f));
    let line = format!(
        "{word} x{quantity}: bill {}; {} IC days ({} work units){FEE_CLAUSE}{}; booking fee {}.",
        bill_text(&quoted.bill),
        quoted.ic_days,
        quoted.work_units,
        fee(quoted.fee_minor),
        fee(quoted.booking_fee_minor),
    );
    say(ctx, line);
    Ok(())
}

fn order(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (_, facility) = here(ctx.w, ctx.actor, front)?;
    let (terms, org) = match raw.split_once('=') {
        Some((terms, org)) => (terms.trim(), Some(org.trim())),
        None => (raw, None),
    };
    let mut words = terms.split_whitespace();
    let word = words.next().ok_or(WORKS_USAGE)?;
    let quantity = typed_runs(words.next());
    let (recipe, pinned) = runs_of(ctx.w, front, &facility, word, quantity)?;
    // The triple (Q-39-30): the requester pays; the beneficiary is the requester unless an
    // officer names their organization.
    let payer = PrincipalId::Object(ctx.actor);
    let beneficiary = match org {
        None | Some("") => payer.clone(),
        Some(text) => {
            let named = mush_economy::parse_principal(ctx, text)
                .filter(|p| matches!(p, PrincipalId::Organization(_)))
                .ok_or("No such organization.")?;
            if !mush_economy::acts_for(ctx.w, ctx.actor, &named) {
                return Err("You do not act for that organization.".to_owned());
            }
            named
        }
    };
    let account = crate::port::credit::own_account(ctx.w, ctx.actor).map(|a| a.id);
    let contract = book(
        ctx,
        Booking {
            front,
            facility: &facility,
            recipe: &recipe,
            pinned: &pinned,
            quantity,
            payer,
            beneficiary,
            account,
        },
    )?;
    let line = format!(
        "Order {}{BOOKED_AT}{}: {word} x{quantity}, {} IC days. Deliver the bill: {}. \
         Booking fee {} held{}.",
        contract.id,
        front.word(),
        days_of(contract.work_units),
        bill_text(&contract.bill),
        cr(ctx, contract.booking_minor),
        if contract.booking_minor > 0 {
            " (forfeit on a cancel)"
        } else {
            ""
        }
    );
    say(ctx, line);
    Ok(())
}

/// **Doc 48 unit EX.9**: the refusal of a house's own order at a facility mothballed for its
/// running costs.
pub const MOTHBALLED: &str = "That facility is mothballed for its running costs: its house places \
                              no order of its own there until they are paid.";

/// **Doc 48e (production G2)**: the refusal of an order at a facility listed for sale.
pub const ON_SALE: &str =
    "That facility is up for sale and takes no new order until the sale closes or is withdrawn.";

/// **What one booking names** (`book`'s terms): the front and its facility, the recipe, the
/// quantity, and the triple's payer and beneficiary with the payer's own account.
pub(crate) struct Booking<'a> {
    /// The front.
    pub front: Front,
    /// The facility.
    pub facility: &'a FacilityRecord,
    /// The recipe.
    pub recipe: &'a mush_industry::RecipeRef,
    /// Its pin.
    pub pinned: &'a mush_industry::PinnedRecipe,
    /// How many.
    pub quantity: u32,
    /// Who pays: `ctx.actor`'s own principal (the industry's budget rule).
    pub payer: PrincipalId,
    /// Who the output is for.
    pub beneficiary: PrincipalId,
    /// The payer's account, when they hold one.
    pub account: Option<AccountId>,
}

/// The refusal of a world whose industry is not wired.
const NO_INDUSTRY: &str = "Industry is not available here.";

/// What an order costs the one who books it, once nothing stands in its way.
pub(crate) struct OrderTerms {
    /// The account that pays.
    account: AccountId,
    /// Whether it is the house's own order at its own facility.
    house: bool,
    /// The booking fee held, minor units.
    pub(crate) booking: u64,
}

/// **Whether `actor` may book an order for `beneficiary` at `facility` now** (B-486), whatever the
/// recipe: the one gate of `+works/order`, the house arm and `port.industry`. What only the moment
/// decides, an action of theirs in flight, is [`book`]'s.
///
/// # Errors
///
/// The refusal the actor reads.
pub(crate) fn order_gate(
    ctx: &impl Reads,
    actor: ObjId,
    front: Front,
    facility: &FacilityRecord,
    beneficiary: &PrincipalId,
    account: Option<AccountId>,
) -> Result<OrderTerms, String> {
    let w = ctx.world();
    if !mush_industry::may_order(w, actor, facility) {
        return Err(format!(
            "The {} here takes no orders from you.",
            front.word()
        ));
    }
    let account = account.ok_or("You hold no credit account to pay from.")?;
    // A house order is an authored facility's operator's own. A bought facility's owner books
    // as any customer and collects through `+yard/collect` (doc 48e, production G4).
    let house = beneficiary == facility.owner() && facility.holding().is_authored();
    // Doc 48 unit EX.9 (Q-48-38, -59): a mothballed facility's house places no order of its own
    // there; a customer's, whose escrow covers its worked cost, still books.
    if house && crate::port::upkeep::mothballed(w, facility.object()) {
        return Err(MOTHBALLED.to_owned());
    }
    // A facility on sale takes no new order: its buyer bought it idle (doc 48e, production G2).
    if mush_market::asset_on_sale(w, facility.object()) {
        return Err(ON_SALE.to_owned());
    }
    let open = open_orders_of(w, actor);
    if open >= MAX_OPEN_CONTRACTS_PER_ACTOR {
        return Err(format!(
            "You already have {open} open orders (the cap is \
             {MAX_OPEN_CONTRACTS_PER_ACTOR}); collect or cancel one first."
        ));
    }
    let booking = if house {
        0
    } else {
        facility.booking_fee_minor().unwrap_or(0)
    };
    if booking > 0 {
        let Some(economy) = w.module_state::<EconomyStore>() else {
            return Err("Your account cannot cover the booking fee.".to_owned());
        };
        if economy.is_frozen() {
            return Err(mush_industry::money::LEDGER_BUSY.to_owned());
        }
        let need = i64::try_from(booking)
            .map_err(|_| "Your account cannot cover the booking fee.".to_owned())?;
        let covered = economy
            .snapshot()
            .account(account)
            .filter(|a| a.status == AccountStatus::Active)
            .and_then(mush_economy::Account::available)
            .is_some_and(|avail| avail >= Amount::from_minor(need));
        if !covered {
            return Err("Your account cannot cover the booking fee.".to_owned());
        }
    }
    // What the industry asks of the draft itself.
    if w.module_state::<mush_industry::IndustryStore>()
        .is_some_and(|store| store.is_facility_quarantined(facility.object()))
    {
        return Err(mush_industry::commands::FACILITY_QUARANTINED.to_owned());
    }
    mush_industry::money::check_wo_accounts_in(
        w,
        &PrincipalId::Object(actor),
        account,
        facility.owner(),
    )
    .map_err(|refusal| refusal.public().to_owned())?;
    // Its limit is of every work order they opened, `@wo/draft`'s too, and not of these alone.
    let (industry, _) = handles(w).ok_or(NO_INDUSTRY)?;
    mush_industry::commands::check_open_orders(
        w,
        actor,
        |token| ctx.record(&industry.requester_orders, token),
        |id| ctx.record(&industry.work_orders, id),
    )?;
    Ok(OrderTerms {
        account,
        house,
        booking,
    })
}

/// **Book one order as `ctx.actor`** (§4.12): the escrow, the booking fee held, the draft, and
/// the contract written. `+works/order` and `+yard/order` front it; doc 39 cut IN.10's house arm
/// (`crate::port::pools`) books a house's yard order through it as the house's helm.
///
/// # Errors
///
/// The refusal the actor reads; nothing stands after one but a closed escrow vault.
pub(crate) fn book(ctx: &mut Ctx<'_>, terms: Booking<'_>) -> Result<WorksContract, String> {
    let Booking {
        front,
        facility,
        recipe,
        pinned,
        quantity,
        payer,
        beneficiary,
        account,
    } = terms;
    if front == Front::Yard && quantity != 1 {
        return Err(YARD_ONE_HULL.to_owned());
    }
    // Security hardening HIGH-51: everything that can refuse the order is asked BEFORE creating a
    // Thing or Vault, so refused orders never leak durable objects or desync RAM/store.
    let OrderTerms {
        account,
        house,
        booking,
    } = order_gate(ctx, ctx.actor, front, facility, &beneficiary, account)?;
    let industry = handles(ctx.w).ok_or(NO_INDUSTRY)?.0;
    if ctx.authoritative_queue_full() || ctx.authoritative_pending(ctx.actor) {
        return Err("You already have an action in flight; try again in a moment.".to_owned());
    }
    let units = pinned.work_units().saturating_mul(u64::from(quantity));
    // The escrow: a crate of its own in the facility (one vault a backing), the vault the
    // requester's (§4.12: custody is the requester's throughout; direct market/move access is
    // barred by PortVenueGate and PortMovePolicy).
    let escrow_crate = ctx
        .w
        .create(
            mush_core::ObjKind::Thing,
            &format!("{} order crate", front.word()),
            mush_core::GOD,
            Some(facility.object()),
        )
        .map_err(|e| e.to_string())?;
    let vault = match crate::port::apply::alloc_vault_id(ctx) {
        Ok(vault) => vault,
        Err(error) => {
            ctx.out.pin_deferred();
            return Err(error);
        }
    };
    mush_economy::create_vault(
        ctx,
        mush_economy::Vault {
            id: vault,
            owner: payer.clone(),
            scope: None,
            name: SmolStr::new(format!("Order {} escrow", vault.0)),
            backing: CustodyRef::Container(escrow_crate),
            status: mush_economy::VaultStatus::Active,
            revision: 1,
        },
    );
    if booking > 0
        && let Err(error) = mush_industry::money::place_booking(
            ctx,
            vault.0,
            account,
            &payer,
            &beneficiary,
            booking,
        )
    {
        let _ = mush_economy::set_vault_status(ctx, vault, mush_economy::VaultStatus::Closed);
        ctx.out.pin_deferred();
        return Err(if error.is_transient() {
            mush_industry::money::LEDGER_BUSY.to_owned()
        } else {
            "Your account cannot cover the booking fee.".to_owned()
        });
    }
    mush_industry::commands::draft(
        ctx,
        &industry,
        &recipes(),
        &mush_industry::commands::Draft {
            pack: recipe.pack().clone(),
            recipe: recipe.id().clone(),
            version: recipe.version(),
            facility: facility.object(),
            quantity,
            account: account.0,
            source: vault.0,
            destination: vault.0,
            beneficiary: mush_economy::principal_token(&beneficiary).to_string(),
        },
    )
    .map_err(|e| {
        let _ = mush_industry::money::settle_booking(ctx, vault.0, None);
        let _ = mush_economy::set_vault_status(ctx, vault, mush_economy::VaultStatus::Closed);
        ctx.out.pin_deferred();
        e.to_string()
    })?;
    let mut bill = bill_of(pinned, quantity);
    // Doc 39 cut IN.9 (§4.7): a hull's parts are the design's, one a slot, delivered as lots.
    if front == Front::Yard {
        bill.extend(design_parts(ctx.w, pinned, quantity));
    }
    let contract = WorksContract {
        id: vault.0,
        front,
        facility: facility.object(),
        escrow_crate,
        requester: ctx.actor,
        payer,
        beneficiary,
        account: account.0,
        house,
        pack: recipe.pack().clone(),
        version: recipe.version(),
        recipe: recipe.id().clone(),
        quantity,
        bill: bill.clone(),
        work_units: units,
        booked_ic: ctx.w.world_ic_now().at,
        booking_minor: booking,
        order: None,
        unbound: 0,
        delivered_ic: None,
        storage_days: 0,
        acts: 0,
        owed: None,
        closed: None,
        stale: false,
        fee_minor: facility.fee_minor(units),
    };
    put(ctx, &contract);
    Ok(contract)
}

/// The actor's open contract `raw` names at this front's facility here.
fn mine(ctx: &Ctx<'_>, front: Front, raw: &str) -> Result<(Desk, WorksContract), String> {
    let desk = here(ctx.w, ctx.actor, front)?;
    let id = raw
        .trim()
        .trim_start_matches('#')
        .parse::<u64>()
        .map_err(|_| NO_ORDER)?;
    if dark_contracts(ctx.w, ctx.actor)
        .iter()
        .any(|(dark, body)| *dark == id && body.may_be_open_at(desk.1.object()))
    {
        return Err(ORDER_DARK.to_owned());
    }
    let c = contract(ctx.w, id)
        .filter(|c| served_at(&desk, c))
        .ok_or(NO_ORDER)?;
    Ok((desk, c))
}

/// Whether `c` is an open order of the facility at `desk`: every act on an order is made there.
pub(crate) fn served_at(desk: &Desk, c: &WorksContract) -> bool {
    c.facility == desk.1.object() && c.closed.is_none()
}

type MovedBundle = (Vec<Goods>, LotLines);

/// The lots of an endpoint: each with its good and its units.
pub(crate) type LotLines = Vec<(LotId, CanonicalId, u64)>;

/// Collect all held bill shortfalls for `c` from `from` into one atomic move bundle. `lots` reads
/// the lots standing there, and is asked only for a bill that is short of parts.
fn collect_all_held_deliveries(
    ctx: &impl Reads,
    c: &WorksContract,
    from: EndpointRef,
    lots: impl Fn(EndpointRef) -> Result<LotLines, String>,
) -> Result<(MovedBundle, Vec<(CanonicalId, u64)>), String> {
    let mut moved_goods: Vec<Goods> = Vec::new();
    let mut moved_lots: Vec<(LotId, CanonicalId, u64)> = Vec::new();
    let mut summary: Vec<(CanonicalId, u64)> = Vec::new();
    let mut any_short = false;
    let mut source_lots: Option<LotLines> = None;

    for line in &c.bill {
        let have = escrow_units(ctx, c, &line.good)?;
        let need = line.units.saturating_sub(have);
        if need == 0 {
            continue;
        }
        any_short = true;
        // Doc 39 cut IN.9: a part moves as its lots, one each, never as a pool.
        if crate::port_tick::is_part(&line.good) {
            let room_lots = MAX_MOVE_LOTS.saturating_sub(moved_lots.len());
            if room_lots == 0 {
                continue;
            }
            let take_cap = usize::try_from(need).unwrap_or(usize::MAX).min(room_lots);
            if source_lots.is_none() {
                source_lots = Some(lots(from)?);
            }
            let lots: Vec<_> = source_lots
                .iter()
                .flatten()
                .filter(|(lot, held, _)| *held == line.good && clean_part(ctx, *lot))
                .take(take_cap)
                .cloned()
                .collect();
            if !lots.is_empty() {
                let count = u64::try_from(lots.len()).unwrap_or(0);
                moved_lots.extend(lots);
                summary.push((line.good.clone(), count));
            }
        } else {
            let carried = carried_units(ctx, from, &line.good)?;
            let take = need.min(carried);
            if take > 0 {
                moved_goods.push(Goods {
                    good: line.good.clone(),
                    units: take,
                });
                summary.push((line.good.clone(), take));
            }
        }
    }

    if !any_short {
        return Err(format!("Order {}'s bill is already covered.", c.id));
    }
    if moved_goods.is_empty() && moved_lots.is_empty() {
        return Err(carries_none(c));
    }
    Ok(((moved_goods, moved_lots), summary))
}

fn carries_none(c: &WorksContract) -> String {
    format!(
        "That hold carries none of order {}'s short bill goods.",
        c.id
    )
}

/// **Where `actor` brings goods to `c` from**, once the order takes any: their hold docked here, or
/// the facility's stores for a house order, `None` until something has opened those.
///
/// # Errors
///
/// The refusal the actor reads.
fn delivery_source(
    ctx: &impl Reads,
    actor: ObjId,
    (entry, facility): &Desk,
    c: &WorksContract,
) -> Result<Option<EndpointRef>, String> {
    if !may_handle(ctx.world(), actor, c) {
        return Err(NO_ORDER.to_owned());
    }
    if bound_order(ctx, c)?.is_some_and(|o| *o.state() != WorkOrderState::Draft) {
        return Err("That order is no longer taking goods.".to_owned());
    }
    if c.owed.is_some() {
        return Err("That order's last delivery is still settling.".to_owned());
    }
    if c.house {
        let stores = crate::port::facility_sale::stores_of(ctx.world(), facility.object());
        return Ok(stores.map(EndpointRef));
    }
    docked_hold(ctx.world(), actor, entry, true).map(Some)
}

/// **What `/deliver <order>=all` would move into `c` now** (B-485), for a feed: the units of each
/// good, of which there is one at least. The command goes through the same two steps. `lots` is the
/// feed's own reading of a source's lots ([`all_lots`]), because one frame asks this of many
/// orders and each reading may walk them all.
///
/// # Errors
///
/// The refusal the actor would read.
pub(crate) fn check_deliver(
    ctx: &impl Reads,
    actor: ObjId,
    desk: &Desk,
    c: &WorksContract,
    lots: impl Fn(EndpointRef) -> Result<LotLines, String>,
) -> Result<Vec<(CanonicalId, u64)>, String> {
    let from = delivery_source(ctx, actor, desk, c)?.ok_or_else(|| carries_none(c))?;
    collect_all_held_deliveries(ctx, c, from, lots).map(|(_, moved)| moved)
}

/// Parse and validate one or more comma-separated `<good> <qty>` items into one atomic move bundle.
fn collect_explicit_deliveries(
    ctx: &Ctx<'_>,
    c: &WorksContract,
    from: EndpointRef,
    right: &str,
) -> Result<(MovedBundle, Vec<(CanonicalId, u64)>), String> {
    let mut parsed: Vec<(CanonicalId, u64)> = Vec::new();
    let mut seen: BTreeSet<CanonicalId> = BTreeSet::new();
    for segment in right.split(',') {
        let mut words = segment.split_whitespace();
        let good = words
            .next()
            .and_then(|w| CanonicalId::new(w).ok())
            .ok_or(WORKS_USAGE)?;
        let units = words
            .next()
            .and_then(|w| w.parse::<u64>().ok())
            .filter(|u| *u > 0)
            .ok_or(WORKS_USAGE)?;
        if words.next().is_some() {
            return Err(WORKS_USAGE.to_owned());
        }
        if !seen.insert(good.clone()) {
            return Err(format!("List {} once in a single delivery.", good.as_str()));
        }
        parsed.push((good, units));
    }
    if parsed.is_empty() || parsed.len() > MAX_BILL_LINES {
        return Err(WORKS_USAGE.to_owned());
    }

    let mut moved_goods: Vec<Goods> = Vec::new();
    let mut moved_lots: Vec<(LotId, CanonicalId, u64)> = Vec::new();
    let mut summary: Vec<(CanonicalId, u64)> = Vec::new();
    let mut source_lots: Option<Vec<(LotId, CanonicalId, u64)>> = None;

    for (good, units) in parsed {
        let line = c
            .bill
            .iter()
            .find(|g| g.good == good)
            .ok_or("That good is not on the order's bill.")?;
        let have = escrow_units(ctx, c, &good)?;
        if have.saturating_add(units) > line.units {
            return Err(format!(
                "The bill takes {} {}; the escrow holds {have}.",
                line.units,
                good.as_str()
            ));
        }
        let carried = carried_units(ctx, from, &good)?;
        if carried < units {
            return Err(format!(
                "That hold carries {carried} {}, not {units}.",
                good.as_str()
            ));
        }
        // Doc 39 cut IN.9: a part moves as its lots, one each, never as a pool.
        if crate::port_tick::is_part(&good) {
            if source_lots.is_none() {
                source_lots = Some(all_lots(ctx, from)?);
            }
            let lots: Vec<_> = source_lots
                .iter()
                .flatten()
                .filter(|(lot, held, _)| *held == good && clean_part(ctx, *lot))
                .take(usize::try_from(units).unwrap_or(usize::MAX))
                .cloned()
                .collect();
            if u64::try_from(lots.len()).unwrap_or(0) < units {
                return Err(format!(
                    "That hold carries no {units} loose {} lots fit to build with.",
                    good.as_str()
                ));
            }
            if moved_lots.len().saturating_add(lots.len()) > MAX_MOVE_LOTS {
                return Err(format!(
                    "One delivery can move at most {MAX_MOVE_LOTS} part lots at a time."
                ));
            }
            moved_lots.extend(lots);
        } else {
            moved_goods.push(Goods {
                good: good.clone(),
                units,
            });
        }
        summary.push((good, units));
    }

    Ok(((moved_goods, moved_lots), summary))
}

fn deliver(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (left, right) = raw.split_once('=').ok_or(WORKS_USAGE)?;
    let (desk, mut c) = mine(ctx, front, left)?;
    let from = match delivery_source(ctx, ctx.actor, &desk, &c)? {
        Some(from) => from,
        None => EndpointRef(stores(ctx, &desk.1)?),
    };
    let (moved, summary) = if right.trim().eq_ignore_ascii_case("all") {
        collect_all_held_deliveries(ctx, &c, from, |at| all_lots(ctx, at))?
    } else {
        collect_explicit_deliveries(ctx, &c, from, right)?
    };
    let (by, escrow) = (ctx.actor, c.escrow());
    owe(ctx, &mut c, by, (from, escrow), moved, Then::Supplied)?;
    let line = if summary.len() == 1 {
        let (good, units) = &summary[0];
        format!(
            "{units} {} moves into order {}{INTO_ESCROW}",
            good.as_str(),
            c.id
        )
    } else {
        let list = summary
            .iter()
            .map(|(good, units)| format!("{units} {}", good.as_str()))
            .collect::<Vec<_>>()
            .join(", ");
        format!("{list} move into order {}{INTO_ESCROW}", c.id)
    };
    say(ctx, line);
    Ok(())
}

/// **Whether `actor` may buy for `c` at all now**, whatever the good: the first gate of `/buy`.
///
/// # Errors
///
/// The refusal the actor reads.
fn check_buyer(ctx: &impl Reads, actor: ObjId, c: &WorksContract) -> Result<(), String> {
    if c.requester != actor || c.house {
        return Err(NO_ORDER.to_owned());
    }
    if bound_order(ctx, c)?.is_some_and(|o| *o.state() != WorkOrderState::Draft) {
        return Err("That order is no longer taking goods.".to_owned());
    }
    if c.owed.is_some() {
        return Err("That order's last delivery is still settling.".to_owned());
    }
    Ok(())
}

/// **What `/buy <order>` would buy for `c` now, or `/buy <order>=<only>`** (Pay Bill), for a feed.
/// The command goes through the same steps. `plan` is the feed's own reading of what a purchase of
/// so many of a good would be ([`crate::port::pools::next_buy`]), because one frame asks it of many
/// orders.
///
/// # Errors
///
/// The refusal the actor would read.
pub(crate) fn check_buy(
    ctx: &impl Reads,
    actor: ObjId,
    c: &WorksContract,
    only: Option<&CanonicalId>,
    plan: impl FnOnce(&CanonicalId, u64) -> Result<Purchase, String>,
) -> Result<Purchase, String> {
    check_buyer(ctx, actor, c)?;
    let (good, want) = crate::port::pools::short_line(ctx, c, only)?.ok_or_else(|| covered(c))?;
    plan(&good, want)
}

/// The line of a bill that wants nothing more.
fn covered(c: &WorksContract) -> String {
    BILL_COVERED.replace("{n}", &c.id.to_string())
}

/// Why `good` cannot be bought for an order now, as `/buy` says it.
pub(crate) fn why_not_bought(w: &World, good: &CanonicalId, error: &BuyError) -> String {
    use mush_market::MarketError;
    let name = || haul::label(w, good);
    match error {
        BuyError::Wait(Wait::OnBoard) => BUY_ON_BOARD.to_owned(),
        BuyError::Wait(Wait::Busy) => BUY_BUSY.to_owned(),
        BuyError::Wait(Wait::Pool) => BUY_POOL.replace("{good}", &name()),
        BuyError::Wait(Wait::Held) => BUY_HELD.replace("{good}", &name()),
        BuyError::Refused(why) | BuyError::Market(MarketError::NoStanding(why)) => {
            (*why).to_owned()
        }
        BuyError::Market(MarketError::Bad(why)) => why.clone(),
        BuyError::Market(MarketError::Contract(_) | MarketError::Economy(_))
        | BuyError::Plain(_) => NO_SELLER.replace("{good}", &name()),
    }
}

/// **`+works/buy <order>[=<good>]`** (doc 48 unit PL.5; Q-48-28): the bill's next short line, or
/// `good`'s, bought at this port's asks straight into the order's escrow, as the requester from
/// their own account: V7's seller and price ([`crate::port::pools::buy_into`]), with no hold.
fn buy(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (left, only) = match raw.split_once('=') {
        Some((left, good)) => (
            left,
            Some(CanonicalId::new(good.trim()).map_err(|_| WORKS_USAGE)?),
        ),
        None => (raw, None),
    };
    let ((entry, _), c) = mine(ctx, front, left)?;
    check_buyer(ctx, ctx.actor, &c)?;
    if only
        .as_ref()
        .is_some_and(|good| !c.bill.iter().any(|line| line.good == *good))
    {
        return Err("That good is not on the order's bill.".to_owned());
    }
    let Some((good, want)) = crate::port::pools::short_line(ctx, &c, only.as_ref())? else {
        say(ctx, covered(&c));
        return Ok(());
    };
    let line = match crate::port::pools::buy_into(ctx, ctx.actor, &entry, c.id, (&good, want)) {
        Ok(Bought::Accepted {
            seller,
            quantity,
            price,
        }) => fill(BOUGHT_INTO, ctx, (&seller, quantity, &good, price), c.id),
        Ok(Bought::Listed {
            seller,
            quantity,
            price,
        }) => fill(LISTED_TO_YOU, ctx, (&seller, quantity, &good, price), c.id),
        Ok(Bought::Wait(wait)) => why_not_bought(ctx.w, &good, &BuyError::Wait(wait)),
        Err(BuyError::Market(error)) => {
            return Err(mush_market::refuse_market(ctx, &error).to_string());
        }
        Err(error) => {
            if let BuyError::Plain(why) = &error {
                tracing::debug!(order = c.id, %why, "tacsim: a player's escrow purchase found no seller");
            }
            return Err(why_not_bought(ctx.w, &good, &error));
        }
    };
    say(ctx, line);
    Ok(())
}

/// One of `+works/buy`'s two purchase lines, filled.
fn fill(
    template: &str,
    ctx: &Ctx<'_>,
    (seller, quantity, good, price): (&str, u64, &CanonicalId, u64),
    order: u64,
) -> String {
    template
        .replace("{seller}", seller)
        .replace("{qty}", &quantity.to_string())
        .replace("{good}", good.as_str())
        .replace("{price}", &cr(ctx, price))
        .replace("{n}", &order.to_string())
}

/// **`+yard/fund <recipe>=<org>`** (doc 48 unit PL.5; Q-48-28): an officer who acts for the
/// organization (`mush_economy::acts_for`: `economy.account.post` on its root, the economy's own
/// "may spend the org's money") orders a hull for it at the yard; the House pays
/// ([`crate::port::pools::request`]).
fn fund(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let usage = "Usage: +yard/fund <recipe>=<org>";
    let desk = here(ctx.w, ctx.actor, front)?;
    if !takes_a_house_order(front, &desk) {
        return Err(FUND_YARD_ONLY.to_owned());
    }
    let (recipe, org) = raw.split_once('=').ok_or(usage)?;
    let (recipe, org) = (recipe.trim(), org.trim());
    if recipe.is_empty() || recipe.contains(char::is_whitespace) || org.is_empty() {
        return Err(usage.to_owned());
    }
    let named = mush_economy::parse_principal(ctx, org)
        .filter(|p| matches!(p, PrincipalId::Organization(_)))
        .ok_or("No such organization.")?;
    let PrincipalId::Organization(id) = named else {
        return Err("No such organization.".to_owned());
    };
    if !mush_economy::acts_for(ctx.w, ctx.actor, &named) {
        return Err("You do not act for that organization.".to_owned());
    }
    let requested = crate::port::pools::request(ctx, id, recipe, ctx.actor)?;
    let name = ctx
        .w
        .module_state::<mush_org::OrgStore>()
        .and_then(|store| store.state().org(id).map(|o| o.name.to_string()))
        .unwrap_or_else(|| org.to_owned());
    say(
        ctx,
        FUNDS_A
            .replace("{org}", &name)
            .replace("{recipe}", recipe)
            .replace("{price}", &cr(ctx, requested.price_minor)),
    );
    say(
        ctx,
        AGENT_BUYS
            .replace("{org}", &name)
            .replace("{days}", &requested.days.to_string()),
    );
    Ok(())
}

/// **Whether `front` at `desk` takes an organization's own order** (`+yard/fund`): only the yard that
/// the houses order at does.
pub(crate) fn takes_a_house_order(front: Front, (entry, _): &Desk) -> bool {
    front == Front::Yard && entry.as_str() == crate::port::pools::YARD_PORT
}

/// How a finished order is collected.
enum Collection {
    /// A hull order's commission, and the lots it consumes.
    Commission(Box<crate::port::commission::YardCommission>, LotLines),
    /// What the escrow holds, which may be nothing, into the hold.
    Move {
        hold: EndpointRef,
        goods: Vec<Goods>,
        lots: LotLines,
        then: Then,
    },
}

/// **How `actor` would collect `c` now**, with the escrow's lots from `lots`: everything that can
/// refuse it, and nothing done yet.
///
/// # Errors
///
/// The refusal the actor reads.
fn collection(
    ctx: &impl Reads,
    actor: ObjId,
    (entry, _): &Desk,
    c: &WorksContract,
    lots: impl FnOnce() -> Result<LotLines, String>,
) -> Result<Collection, String> {
    if !may_handle(ctx.world(), actor, c) {
        return Err(NO_ORDER.to_owned());
    }
    let then = match order_state(ctx, c)? {
        Some(WorkOrderState::Completed { .. }) => Then::Collected,
        Some(WorkOrderState::Cancelled | WorkOrderState::Failed) => Then::Returned,
        _ => return Err("That order has nothing to collect yet.".to_owned()),
    };
    if c.owed.is_some() {
        return Err(SETTLING.to_owned());
    }
    let lots = lots()?;
    // Doc 39 cut IN.9: a delivered hull order is collected by its commission, never into a hold.
    if then == Then::Collected && holds_kit(&lots) {
        let (record, consumed) = commission_record(ctx, actor, c, entry, lots)?;
        return Ok(Collection::Commission(Box::new(record), consumed));
    }
    let hold = docked_hold(ctx.world(), actor, entry, true)?;
    let goods = escrow_goods(ctx, c)?;
    if output_settling(ctx, &lots) {
        return Err(SETTLING.to_owned());
    }
    Ok(Collection::Move {
        hold,
        goods,
        lots,
        then,
    })
}

/// **Whether `/collect <order>` would take `c` now** (B-485), for a feed that has read the escrow's
/// `lots`. The command goes through the same step.
///
/// # Errors
///
/// The refusal the actor would read.
pub(crate) fn check_collect(
    ctx: &impl Reads,
    actor: ObjId,
    desk: &Desk,
    c: &WorksContract,
    lots: &LotLines,
) -> Result<(), String> {
    collection(ctx, actor, desk, c, || Ok(lots.clone())).map(drop)
}

/// **Whether the arm still has work on a finished order's `lots`** before they can be collected: a
/// bulk output is pooled first (doc 39 cut IN.5), and a part output commissioned (IN.7). A hull
/// order's lots wait for its own commission.
pub(crate) fn output_settling(ctx: &impl Reads, lots: &LotLines) -> bool {
    !holds_kit(lots) && (!bulk_lots(lots).is_empty() || untraced_part(ctx, lots).is_some())
}

fn collect(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (desk, mut c) = mine(ctx, front, raw)?;
    let lots = || escrow_lots(ctx, c.escrow());
    let (hold, goods, lots, then) = match collection(ctx, ctx.actor, &desk, &c, lots)? {
        Collection::Commission(record, consumed) => {
            return commission(ctx, &mut c, *record, consumed);
        }
        Collection::Move {
            hold,
            goods,
            lots,
            then,
        } => (hold, goods, lots, then),
    };
    if goods.is_empty() && lots.is_empty() {
        close(
            ctx,
            &mut c,
            if then == Then::Collected {
                Close::Collected
            } else {
                Close::Cancelled
            },
        );
        say(
            ctx,
            format!("Order {} is closed; its escrow was empty.", c.id),
        );
        return Ok(());
    }
    let words = describe(&goods, &lots);
    let (by, escrow) = (ctx.actor, c.escrow());
    owe(ctx, &mut c, by, (escrow, hold), (goods, lots), then)?;
    say(ctx, format!("Order {}: {words}{INTO_HOLD}", c.id));
    Ok(())
}

/// Whether `lots` are a hull order's (doc 39 cut IN.9): one of them is a hull kit.
fn holds_kit(lots: &LotLines) -> bool {
    lots.iter()
        .any(|(_, good, _)| crate::port::commission::is_kit(good))
}

/// **What `+yard/collect` on a delivered hull order commissions** (doc 39 cut IN.9, §4.13), and the
/// kit and the parts it consumes, the kit first. Nothing is written.
///
/// # Errors
///
/// The refusal the actor reads.
fn commission_record(
    ctx: &impl Reads,
    actor: ObjId,
    c: &WorksContract,
    entry: &CanonicalId,
    lots: LotLines,
) -> Result<(crate::port::commission::YardCommission, LotLines), String> {
    use crate::port::commission::{Step, YardCommission, design_of_kit, is_kit, next_mark};
    let w = ctx.world();
    let (kit, kit_good, _) = lots
        .iter()
        .find(|(_, good, _)| is_kit(good))
        .cloned()
        .ok_or("That order delivered no kit.")?;
    let design = design_of_kit(&kit_good).ok_or("That order's kit names no design.")?;
    let ship = w
        .module_state::<TacsimStore>()
        .and_then(|store| store.definitions().specs.get(&design))
        .and_then(|spec| spec.logistics.as_ref())
        .ok_or("The yard has no plans for that design.")?
        .drive
        .is_some();
    if crate::port::commission::commission(w, c.id).is_some() {
        return Err("That order is already being commissioned.".to_owned());
    }
    // Security hardening CRIT-20: require every design part slot to be present as a clean lot in
    // the escrow (unheld or held by this contract) and consume those exact lots with the kit.
    let mut need =
        design_parts_map(w, &design).ok_or("The yard has no parts list for that design.")?;
    let mut chosen_parts: Vec<(LotId, CanonicalId, u64)> = Vec::new();
    for (lot, good, qty) in lots.iter().filter(|(lot, ..)| *lot != kit) {
        if !clean_escrow_part(ctx, c.id, *lot) {
            continue;
        }
        if let Some(left) = need.get_mut(good)
            && *qty > 0
            && *left >= *qty
        {
            *left = left.saturating_sub(*qty);
            chosen_parts.push((*lot, good.clone(), *qty));
        }
    }
    if need.values().any(|left| *left > 0) {
        return Err(
            "That order's escrow does not carry all required clean parts to commission the hull."
                .to_owned(),
        );
    }
    let parts: Vec<LotId> = chosen_parts.iter().map(|(lot, ..)| *lot).collect();
    let mut consume_lots = Vec::with_capacity(chosen_parts.len().saturating_add(1));
    consume_lots.push((kit, kit_good, 1));
    consume_lots.extend(chosen_parts);
    let (n, mark) = next_mark(w);
    let record = YardCommission {
        order: c.id,
        work_order: c.order.ok_or(NO_ORDER)?,
        facility: c.facility,
        home: entry.clone(),
        design,
        requester: actor,
        beneficiary: c.beneficiary.clone(),
        mark,
        n,
        ship,
        kit,
        parts,
        step: Step::Consuming,
        row: None,
        hold: None,
        at_ic: w.world_ic_now().at,
    };
    record.check()?;
    record.check_parts(w)?;
    // Security hardening HIGH-51: validate the WorksAct before anything persists `YardCommission`,
    // so an invalid/full ledger never leaves an orphaned commission record.
    let escrow = c.escrow();
    let preview_act = WorksAct {
        act: c
            .acts
            .checked_add(1)
            .ok_or("That order's ledger is full.")?,
        by: actor,
        from: escrow.vault().0,
        to: escrow.vault().0,
        goods: Vec::new(),
        lots: consume_lots.iter().map(|(lot, ..)| *lot).collect(),
        then: Then::Commissioned,
        tries: 1,
    };
    preview_act.check()?;
    Ok((record, consume_lots))
}

/// **`+yard/collect` on a delivered hull order** (doc 39 cut IN.9, §4.13): the commission
/// record first, then the one move that consumes the kit and the parts in the escrow.
fn commission(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    record: crate::port::commission::YardCommission,
    consume_lots: LotLines,
) -> Result<(), String> {
    let (by, escrow) = (ctx.actor, c.escrow());
    crate::port::commission::put(ctx, &record);
    // HIGH-51: pin_deferred if `owe` fails.
    if let Err(error) = owe(
        ctx,
        c,
        by,
        (escrow, escrow),
        (Vec::new(), consume_lots),
        Then::Commissioned,
    ) {
        ctx.out.pin_deferred();
        return Err(error);
    }
    say(
        ctx,
        format!(
            "Order {}{COMMISSIONS_AS}{}; she is handed over when the work is done.",
            c.id, record.mark
        ),
    );
    Ok(())
}

/// The bulk lots among `lots`, the first of each good (doc 39 cut IN.5: one dissolve a pool an
/// act, since a bundle mutates a pool's key once).
fn bulk_lots(lots: &[(LotId, CanonicalId, u64)]) -> Vec<(LotId, CanonicalId, u64)> {
    let mut seen = std::collections::BTreeSet::new();
    lots.iter()
        // Doc 39 cut IN.9: a hull kit is never pooled; the commission consumes it whole.
        .filter(|(_, good, _)| {
            !crate::port_tick::is_part(good)
                && !crate::port::commission::is_kit(good)
                && seen.insert(good.clone())
        })
        .cloned()
        .collect()
}

// ---- the house arm's seams (doc 39 cut IN.10) -----------------------------------------------

/// An open contract by its number, `None` when it closed or there is none.
///
/// # Errors
///
/// The contract does not read (B-552). A house's agent books a closed order again, so an unread
/// one is never handed to it as closed.
pub(crate) fn open_contract(w: &World, id: u64) -> Result<Option<WorksContract>, String> {
    let state = w
        .module_state::<TacsimStore>()
        .and_then(|store| store.works_contract(id));
    if matches!(state, Some(WorksState::Unreadable(_))) {
        return Err(ORDER_DARK.to_owned());
    }
    Ok(contract(w, id).filter(|c| c.closed.is_none()))
}

/// **Whether a house order's contract ended before its output** (doc 48e, production G11, for
/// `crate::port::pools`): closed cancelled, failed or seized; or still open on a cancelled or
/// failed work order, or on a draft that never bound, with its bill waiting in the escrow (a
/// house's agent docks no hold to return it to). `Some(true)` while it is still open, so its
/// escrow is to be carried ([`carry_into`]); `Some(false)` once closed; `None` while it runs, once
/// collected, or when its record does not read.
pub(crate) fn ended_early(ctx: &Ctx<'_>, id: u64) -> Option<bool> {
    let c = contract(ctx.w, id)?;
    match c.closed {
        Some(Close::Collected) => None,
        Some(Close::Cancelled | Close::Failed | Close::Seized) => Some(false),
        None => {
            let dead = matches!(
                order_state(ctx, &c).ok()?,
                Some(WorkOrderState::Cancelled | WorkOrderState::Failed)
            ) || (c.order.is_none() && c.unbound >= MAX_UNBOUND_FIRES);
            dead.then_some(true)
        }
    }
}

/// **A house order's bill carried into its next booking** (doc 48e, production G11, for
/// `crate::port::pools`): the escrow of contract `id`, which ended early ([`ended_early`]), moved
/// into `to` as its requester under its own ledger, one good or the lots a move; the last move's
/// landing closes it as its order ended. `Ok(true)` once it is closed (an empty escrow closes at
/// once).
///
/// One good a move because `to` is a fresh escrow: the move's `transfer` opens each pool there by
/// writing the escrow's pool census, and a bundle writes a key once, so two goods in one move
/// were refused at every try.
///
/// # Errors
///
/// The move does not check, or the contract or its escrow does not read.
pub(crate) fn carry_into(ctx: &mut Ctx<'_>, id: u64, to: EndpointRef) -> Result<bool, String> {
    let Some(mut c) = open_contract(ctx.w, id)? else {
        return Ok(true);
    };
    if c.owed.is_some() {
        return Ok(false);
    }
    let (mut goods, lots) = escrow_contents(ctx, &c)?;
    if goods.is_empty() && lots.is_empty() {
        let failed = order_state(ctx, &c)?.is_none_or(|state| state == WorkOrderState::Failed);
        close(
            ctx,
            &mut c,
            if failed {
                Close::Failed
            } else {
                Close::Cancelled
            },
        );
        return Ok(true);
    }
    let last = goods.len() + usize::from(!lots.is_empty()) == 1;
    let then = if last { Then::Returned } else { Then::Supplied };
    let moving = if goods.is_empty() {
        (Vec::new(), lots)
    } else {
        goods.truncate(1);
        (goods, Vec::new())
    };
    let (by, escrow) = (c.requester, c.escrow());
    owe(ctx, &mut c, by, (escrow, to), moving, then)?;
    Ok(false)
}

/// The state of a contract's work order, once its draft landed.
///
/// # Errors
///
/// The work order does not read.
pub(crate) fn order_state(
    ctx: &impl Reads,
    c: &WorksContract,
) -> Result<Option<WorkOrderState>, String> {
    Ok(bound_order(ctx, c)?.map(|o| *o.state()))
}

/// The lots in a bay's or a storefront's endpoint, at most a move's worth, for a lister that
/// offers what it can see: one that does not read lists nothing. An order's own escrow is read
/// with [`escrow_lots`], which says so.
pub(crate) fn lots_in(ctx: &Ctx<'_>, endpoint: EndpointRef) -> Vec<(LotId, CanonicalId, u64)> {
    escrow_lots(ctx, endpoint).unwrap_or_default()
}

/// **The unheld lots of `good` in an endpoint**, with each one's quantity and grade, at most
/// `max` (doc 50b): filtered by good and by hold before the cut, so lots of other goods, or held
/// ones, never crowd out the ones asked for. Of lots that do not read there are none.
pub(crate) fn unheld_lots_of(
    ctx: &Ctx<'_>,
    endpoint: EndpointRef,
    good: &CanonicalId,
    max: usize,
) -> Vec<(LotId, u64, u8)> {
    let Some((_, inventory)) = handles(ctx.w) else {
        return Vec::new();
    };
    mush_inventory::lots_at(ctx, &inventory, endpoint)
        .unwrap_or_default()
        .into_iter()
        .filter(|lot| {
            lot.commodity() == good
                && matches!(ctx.action_state(&inventory.lot_holds, &lot.id()), Ok(None))
        })
        .take(max)
        .map(|lot| (lot.id(), lot.quantity(), lot.grade().get()))
        .collect()
}

/// **A house order's supply** (doc 39 cut IN.10): `goods` and `lots` from `from` into contract
/// `id`'s escrow, owed as `by` — the `+yard/deliver` move with the source the arm bought from.
///
/// # Errors
///
/// The order is gone, settling, past its draft, does not read, or the move does not check.
pub(crate) fn supply_from(
    ctx: &mut Ctx<'_>,
    id: u64,
    by: ObjId,
    from: EndpointRef,
    (goods, lots): (Vec<Goods>, Vec<(LotId, CanonicalId, u64)>),
) -> Result<(), String> {
    let mut c = open_contract(ctx.w, id)?.ok_or(NO_ORDER)?;
    if c.owed.is_some() {
        return Err(SETTLING.to_owned());
    }
    if order_state(ctx, &c)?.is_some_and(|state| state != WorkOrderState::Draft) {
        return Err("That order is no longer taking goods.".to_owned());
    }
    let escrow = c.escrow();
    owe(
        ctx,
        &mut c,
        by,
        (from, escrow),
        (goods, lots),
        Then::Supplied,
    )
}

/// **The recipe at `facility` that makes `good`** (the owner's IN.11 ruling on the house restock,
/// 2026-11-05): the latest one whose outputs name it.
pub(crate) fn recipe_making(
    w: &World,
    facility: &FacilityRecord,
    good: &CanonicalId,
) -> Option<(mush_industry::RecipeRef, mush_industry::PinnedRecipe)> {
    menu(w, facility)
        .into_iter()
        .find(|(_, pinned)| pinned.outputs().iter().any(|line| line.commodity() == good))
}

/// **A house order's part collection** (the owner's IN.11 ruling on the house restock,
/// 2026-11-05): a completed order's escrow moved into `to` — the house's hull order's escrow —
/// owed as `requester` (the house's helm), the `+works/collect` body with the destination the
/// arm names. A part output is commissioned first (IN.7), so this waits while it settles.
///
/// # Errors
///
/// Nothing to collect yet, the order still settling, or a record that does not read.
pub(crate) fn collect_into(
    ctx: &mut Ctx<'_>,
    id: u64,
    requester: ObjId,
    to: EndpointRef,
) -> Result<(), String> {
    let mut c = open_contract(ctx.w, id)?.ok_or(NO_ORDER)?;
    if !matches!(
        order_state(ctx, &c)?,
        Some(WorkOrderState::Completed { .. })
    ) {
        return Err("That order has nothing to collect yet.".to_owned());
    }
    if c.owed.is_some() {
        return Err(SETTLING.to_owned());
    }
    let (goods, lots) = escrow_contents(ctx, &c)?;
    if output_settling(ctx, &lots) {
        return Err(SETTLING.to_owned());
    }
    if goods.is_empty() && lots.is_empty() {
        close(ctx, &mut c, Close::Collected);
        return Ok(());
    }
    let escrow = c.escrow();
    owe(
        ctx,
        &mut c,
        requester,
        (escrow, to),
        (goods, lots),
        Then::Collected,
    )
}

/// **A house order's collection** (doc 39 cut IN.10): a delivered hull order commissioned as
/// `requester` (the house's helm), the `+yard/collect` body; the hull is titled to the order's
/// beneficiary, the house.
///
/// # Errors
///
/// Nothing to collect yet, the order still settling, or the commission refused.
pub(crate) fn commission_as(ctx: &mut Ctx<'_>, id: u64, requester: ObjId) -> Result<(), String> {
    let mut c = open_contract(ctx.w, id)?.ok_or(NO_ORDER)?;
    if !matches!(
        order_state(ctx, &c)?,
        Some(WorkOrderState::Completed { .. })
    ) {
        return Err("That order has nothing to collect yet.".to_owned());
    }
    if c.owed.is_some() {
        return Err(SETTLING.to_owned());
    }
    let facility = facility_record(ctx.w, c.facility).ok_or(NO_ORDER)?;
    let entry = port_of(ctx.w, &facility).ok_or(NO_ORDER)?;
    let lots = escrow_lots(ctx, c.escrow())?;
    let (record, consumed) = commission_record(ctx, requester, &c, &entry, lots)?;
    let saved = ctx.actor;
    ctx.actor = requester;
    let done = commission(ctx, &mut c, record, consumed);
    ctx.actor = saved;
    done
}

fn describe(goods: &[Goods], lots: &[(LotId, CanonicalId, u64)]) -> String {
    let mut parts: Vec<String> = goods
        .iter()
        .map(|g| format!("{} {}", g.units, g.good.as_str()))
        .collect();
    parts.extend(
        lots.iter()
            .map(|(_, good, n)| format!("{n} {} (lot)", good.as_str())),
    );
    parts.join(", ")
}

/// What an order's escrow holds: its pooled goods and its lots.
///
/// # Errors
///
/// The work order, a pool or the lots do not read (B-552). A caller closes a contract over an
/// empty escrow, so an unread one is never handed to it as empty: the goods would be stranded.
fn escrow_contents(ctx: &impl Reads, c: &WorksContract) -> Result<MovedBundle, String> {
    Ok((escrow_goods(ctx, c)?, escrow_lots(ctx, c.escrow())?))
}

/// The pooled half of [`escrow_contents`].
fn escrow_goods(ctx: &impl Reads, c: &WorksContract) -> Result<Vec<Goods>, String> {
    // The bill's goods, and (doc 39 cut IN.5) the order's pooled bulk outputs; a part output
    // stays a lot. Doc 38a/b (Astra #4): so does a part on the bill — it moves only as its lots,
    // and a bulk line for it would make the whole return refuse.
    let mut named: Vec<CanonicalId> = c
        .bill
        .iter()
        .map(|g| g.good.clone())
        .filter(|good| !crate::port_tick::is_part(good))
        .collect();
    if let Some(order) = bound_order(ctx, c)? {
        for line in order.pinned().outputs() {
            if !crate::port_tick::is_part(line.commodity()) && !named.contains(line.commodity()) {
                named.push(line.commodity().clone());
            }
        }
    }
    let mut goods = Vec::new();
    for good in named {
        let units = escrow_units(ctx, c, &good)?;
        if units > 0 {
            goods.push(Goods { good, units });
        }
    }
    Ok(goods)
}

/// **The work order that `actor` may cancel for `c` now**.
///
/// # Errors
///
/// The refusal the actor reads.
pub(crate) fn cancelable(
    ctx: &impl Reads,
    actor: ObjId,
    c: &WorksContract,
) -> Result<WorkOrder, String> {
    // The cancel authority is the requester's (Q-39-29, Q-39-30); the facility cancels only an
    // unfunded order, which is the arm's.
    if c.requester != actor {
        return Err(
            "Only the one who booked an order may cancel it; the works cancels only an \
             unfunded one."
                .to_owned(),
        );
    }
    let Some(id) = c.order else {
        return Err("That order is still being drafted; try again shortly.".to_owned());
    };
    let order = work_order(ctx, id)?.ok_or(NO_ORDER)?;
    if order.state().is_terminal() {
        return Err("That order is already finished.".to_owned());
    }
    if let Some(refusal) = mush_industry::provider::cancel_cutoff(&order) {
        return Err(refusal.to_owned());
    }
    Ok(order)
}

/// **What a cancel of `order` forfeits now for the work done**, minor units, beside its booking fee.
pub(crate) fn cancel_forfeit(w: &World, order: &WorkOrder) -> u64 {
    mush_industry::money::live_hold_in(w, order.id()).map_or(0, |hold| {
        let held = u64::try_from(hold.amount.minor()).unwrap_or(0);
        mush_industry::money::cancel_forfeit_minor(w, order, held)
    })
}

fn cancel(ctx: &mut Ctx<'_>, front: Front, raw: &str) -> Result<(), String> {
    let (_, c) = mine(ctx, front, raw)?;
    let order = cancelable(ctx, ctx.actor, &c)?;
    let forfeit = cancel_forfeit(ctx.w, &order);
    mush_industry::commands::submit(
        ctx,
        IndustryVerb::WoCancel,
        json!({ "order": order.id().to_string() }),
        "works.cancel",
    )
    .map_err(|e| e.to_string())?;
    let line = format!(
        "Order {} canceled: the bill comes back to your hold; the booking fee {} and the work \
         done, {}, are forfeit.",
        c.id,
        cr(ctx, c.booking_minor),
        cr(ctx, forfeit)
    );
    say(ctx, line);
    Ok(())
}

/// Record a move as owed and submit it as `by`.
fn owe(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    by: ObjId,
    (from, to): (EndpointRef, EndpointRef),
    (goods, lots): (Vec<Goods>, Vec<(LotId, CanonicalId, u64)>),
    then: Then,
) -> Result<(), String> {
    let act = WorksAct {
        act: c
            .acts
            .checked_add(1)
            .ok_or("That order's ledger is full.")?,
        by,
        from: from.vault().0,
        to: to.vault().0,
        goods,
        lots: lots.into_iter().map(|(lot, ..)| lot).collect(),
        then,
        tries: 1,
    };
    act.check()?;
    c.owed = Some(act.clone());
    put(ctx, c);
    submit(ctx, c.id, &act);
    Ok(())
}

fn close(ctx: &mut Ctx<'_>, c: &mut WorksContract, how: Close) {
    c.closed = Some(how);
    c.owed = None;
    put(ctx, c);
    let _ = mush_economy::set_vault_status(ctx, VaultId(c.id), mush_economy::VaultStatus::Closed);
}

/// Submit `owed` as its actor (the bay's swap).
/// Submit an owed move under `contract`'s ledger as its `by` (the house arm's hold moves too).
pub(crate) fn submit_move(ctx: &mut Ctx<'_>, contract: u64, owed: &WorksAct) -> bool {
    submit(ctx, contract, owed)
}

fn submit(ctx: &mut Ctx<'_>, contract: u64, owed: &WorksAct) -> bool {
    // Doc 48 unit PL.6 & HIGH-51: one submission an actor a drain, and never when queue is full.
    if ctx.authoritative_queue_full() || ctx.authoritative_pending(owed.by) {
        return false;
    }
    let Some(action) = ctx
        .w
        .module_state::<WorksHandles>()
        .and_then(|h| h.action.clone())
    else {
        return false;
    };
    let Ok(key) = mush_core::IdempotencyKeyText::parse_canonical(format!(
        "tacsim.works/{contract}/{}/{}",
        owed.act, owed.tries
    )) else {
        return false;
    };
    let saved = ctx.actor;
    ctx.actor = owed.by;
    ctx.submit_authoritative(
        action,
        PerceivedRef::SelfActor,
        vec![],
        json!({"contract": contract, "act": owed.act}),
        key,
    );
    ctx.actor = saved;
    true
}

/// Submit one industry verb as `who` (the arm's swap).
///
/// **One submission an actor a drain** (doc 48 unit PL.6). The engine queues one authoritative
/// submission an actor, and a second in the same drain voids both. The arm submits as each
/// contract's requester and never asked, so two orders of one captain finishing together never
/// delivered: each fire voided both delivers. A submission for an actor who already has one in
/// flight is skipped, as the field and detachment ticks skip theirs; the arm's next fire makes it.
fn submit_as(ctx: &mut Ctx<'_>, who: ObjId, verb: IndustryVerb, params: Value, tag: &str) {
    if ctx.authoritative_queue_full() || ctx.authoritative_pending(who) {
        return;
    }
    let saved = ctx.actor;
    ctx.actor = who;
    if let Err(error) = mush_industry::commands::submit(ctx, verb, params, tag) {
        tracing::warn!(%error, "tacsim: the works arm could not submit");
    }
    ctx.actor = saved;
}

// ---- the arm --------------------------------------------------------------------------------

/// **The works arm** (Q-39-7, Q-39-28; the port tick): for every open contract — settle a
/// landed move or resubmit it, bind a landed draft, submit a covered order when the facility
/// has a slot (in booking order, so orders queue), deliver a finished one, settle the booking
/// fee, return a cancelled bill, collect a house order, and charge storage after 28 IC days.
/// An order whose records do not read waits for a fire that reads them (B-552): it is neither
/// submitted, returned nor closed on a guess.
pub(crate) fn tick(ctx: &mut Ctx<'_>) {
    let mut open: Vec<WorksContract> = open_contracts(ctx.w).cloned().collect();
    if open.is_empty() {
        return;
    }
    open.sort_by_key(|c| (c.booked_ic, c.id));
    let mut free: BTreeMap<ObjId, u64> = BTreeMap::new();
    // Read once for the whole fire: what a step moves is only submitted, and lands after it.
    let standing = lots_of(ctx, open.iter().map(WorksContract::escrow));
    for mut c in open {
        if settle(ctx, &mut c) {
            continue;
        }
        let lots = standing.get(&c.escrow());
        step(ctx, &mut c, &mut free, lots);
    }
}

/// A move owed: settled when its ledger shows it landed, else resubmitted or given up.
fn settle(ctx: &mut Ctx<'_>, c: &mut WorksContract) -> bool {
    let Some(owed) = c.owed.clone() else {
        return false;
    };
    // A ledger that does not read: whether the goods moved is not known, so the move stays owed
    // and spends no try.
    let Ok(acts) = landed(ctx, c.id) else {
        return true;
    };
    if acts >= owed.act {
        // Read before anything is settled: how a returned bill closes is its work order's.
        let failed = if owed.then == Then::Returned {
            match order_state(ctx, c) {
                Ok(state) => state.is_none_or(|state| state == WorkOrderState::Failed),
                Err(_) => return true,
            }
        } else {
            false
        };
        c.acts = owed.act;
        c.owed = None;
        match owed.then {
            Then::Supplied | Then::Pooled | Then::Held => put(ctx, c),
            Then::Collected => close(ctx, c, Close::Collected),
            Then::Seized => close(ctx, c, Close::Seized),
            Then::Commissioned => {
                crate::port::commission::consumed(ctx, c.id);
                close(ctx, c, Close::Collected);
            }
            Then::Returned => close(
                ctx,
                c,
                if failed {
                    Close::Failed
                } else {
                    Close::Cancelled
                },
            ),
        }
        return true;
    }
    // Doc 48 unit PL.6: an actor with a submission in flight waits, and spends no try.
    if ctx.authoritative_pending(owed.by) {
        return true;
    }
    if owed.tries >= MAX_TRIES {
        c.owed = None;
        put(ctx, c);
        ctx.out.info(
            c.requester,
            format!(
                "Order {}: the goods could not be moved; nothing moved.",
                c.id
            ),
        );
        return true;
    }
    let mut again = owed;
    again.tries = again.tries.saturating_add(1);
    c.owed = Some(again.clone());
    put(ctx, c);
    submit(ctx, c.id, &again);
    true
}

/// **The last move landed under `contract`'s ledger**, 0 before the first.
///
/// # Errors
///
/// The ledger does not read, or is another contract's (B-552). Taken for 0, a move that landed
/// would be reported as never made, and the next one would settle without moving anything.
pub(crate) fn landed(ctx: &impl Reads, contract: u64) -> Result<u32, String> {
    let handles = ctx
        .world()
        .module_state::<WorksHandles>()
        .ok_or_else(|| unread(ORDER_DARK, &"no works ledgers"))?;
    match ctx.record(&handles.ledgers, &contract) {
        Ok(None) => Ok(0),
        Ok(Some(ledger)) if ledger.contract == contract => Ok(ledger.acts),
        Ok(Some(_)) => Err(unread(
            ORDER_DARK,
            &"a works ledger is stored under another contract's key",
        )),
        Err(error) => Err(unread(ORDER_DARK, &error)),
    }
}

/// One contract's step. `lots` are those in its escrow, none when they do not read: what needs
/// them waits.
#[allow(clippy::too_many_lines)] // one contract's step through its states, in order
fn step(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    free: &mut BTreeMap<ObjId, u64>,
    lots: Option<&LotLines>,
) {
    let Some(facility) = facility_record(ctx.w, c.facility) else {
        return;
    };
    // Bind the draft once it landed. While the work orders do not read nobody knows whether it
    // did, so the fire does not count.
    let Ok(bound) = c.order.map_or_else(|| bind(ctx, c), |id| Ok(Some(id))) else {
        return;
    };
    let Some(id) = bound else {
        c.unbound = c.unbound.saturating_add(1);
        if c.unbound >= MAX_UNBOUND_FIRES {
            let _ = mush_industry::money::settle_booking(ctx, c.id, None);
            fail_back(ctx, c, &facility, lots);
        } else {
            put(ctx, c);
        }
        return;
    };
    if c.order.is_none() {
        c.order = Some(id);
        put(ctx, c);
    }
    let Ok(Some(order)) = work_order(ctx, id) else {
        return;
    };
    let phase = Phase::of(c, Ok(Some(&order)), || shortfall(ctx, c).map_err(drop));
    if let Ok(phase) = &phase {
        crate::port_industry_feed::order_stands(ctx.w, c, phase);
    }
    let payee = mush_industry::money::facility_payee_account(ctx, c.facility, AccountId(c.account));
    match order.state() {
        WorkOrderState::Draft => {
            if phase != Ok(Phase::Supplied) {
                // Security hardening CRIT-20: lock any unheld design-part lots that arrived in a
                // yard escrow (e.g., via `+yard/buy` or `carry_into`) while waiting for the rest
                // of the bill, without delaying `WoSubmit` once the bill is covered.
                owe_hold_yard_parts(ctx, c, lots);
                return;
            }
            // Doc 48 unit PL.9 (Q-48-53): the fee is pinned at booking. `money::place` charges
            // the live fee, so an order whose facility's fee has risen since its booking (an
            // owner's margin, a staff re-term) would be charged a price nobody quoted: the
            // facility cancels it instead, and the requester, who did nothing wrong, has the
            // booking fee and the bill back. A fee that held or fell is charged as it stands, so
            // a re-term that did not raise the price (its customers, a lower margin) leaves the
            // order to run. (Doc 48 section 4.3's fix cancelled on any re-term.)
            if fee_risen(&facility, c) {
                if !c.stale {
                    c.stale = true;
                    put(ctx, c);
                    let back = if c.booking_minor > 0 {
                        format!(
                            "the booking fee {} and the bill come back",
                            cr(ctx, c.booking_minor)
                        )
                    } else {
                        "the bill comes back".to_owned()
                    };
                    ctx.out.info(
                        c.requester,
                        format!(
                            "Order {}: the {} raised its fee after your booking, so it \
                             cancels the order; {back} to you.",
                            c.id,
                            c.front.word()
                        ),
                    );
                }
                submit_as(
                    ctx,
                    c.requester,
                    IndustryVerb::WoCancel,
                    json!({ "order": WorkOrderId(id).to_string() }),
                    "works.stale",
                );
                return;
            }
            // Doc 48 unit PL.6: the submit waits a fire while the requester has one in flight,
            // before it takes a slot or places the budget hold.
            if ctx.authoritative_pending(c.requester) {
                return;
            }
            let slots = free
                .entry(c.facility)
                .or_insert_with(|| slots_free(ctx, &facility).unwrap_or(0));
            if *slots == 0 {
                // Queued behind an earlier booking, or a slot book that does not read: nothing
                // this fire.
                return;
            }
            let hold = match mush_industry::money::live_hold(ctx, WorkOrderId(id)) {
                Some(hold) => Ok(hold.id),
                None => mush_industry::money::place(ctx, &order),
            };
            match hold {
                Ok(hold) => {
                    *slots -= 1;
                    submit_as(
                        ctx,
                        c.requester,
                        IndustryVerb::WoSubmit,
                        json!({ "order": WorkOrderId(id).to_string(), "hold": hold.0 }),
                        "works.submit",
                    );
                }
                Err(error) if error.is_transient() => {}
                Err(_) => {
                    // Unfunded: the facility cancels it (§4.12), the booking fee forfeit.
                    submit_as(
                        ctx,
                        c.requester,
                        IndustryVerb::WoCancel,
                        json!({ "order": WorkOrderId(id).to_string() }),
                        "works.unfunded",
                    );
                    ctx.out.info(
                        c.requester,
                        format!(
                            "Order {}: your account cannot cover the fee, so the {} cancels it.",
                            c.id,
                            c.front.word()
                        ),
                    );
                }
            }
        }
        WorkOrderState::AwaitingDelivery => {
            submit_as(
                ctx,
                c.requester,
                IndustryVerb::WoDeliver,
                json!({ "order": WorkOrderId(id).to_string() }),
                "works.deliver",
            );
        }
        WorkOrderState::Completed { .. } => {
            let now = ctx.w.world_ic_now().at;
            if c.delivered_ic.is_none() {
                c.delivered_ic = Some(now);
                let _ = mush_industry::money::settle_booking(ctx, c.id, None);
                put(ctx, c);
                ctx.out.info(
                    c.requester,
                    format!(
                        "Order {}{DELIVERED_AT}{}: `{} /collect {}` takes it.",
                        c.id,
                        c.front.word(),
                        c.front.verb(),
                        c.id
                    ),
                );
            }
            // Doc 39 cut IN.5 (§4.3): a pooled output is dissolved in the escrow first.
            let Some(lots) = lots else {
                return;
            };
            let bulk = bulk_lots(lots);
            if c.owed.is_none() && !bulk.is_empty() {
                let (requester, escrow) = (c.requester, c.escrow());
                if let Err(error) = owe(
                    ctx,
                    c,
                    requester,
                    (escrow, escrow),
                    (Vec::new(), bulk),
                    Then::Pooled,
                ) {
                    tracing::warn!(contract = c.id, %error, "tacsim: a works output was not pooled");
                }
                return;
            }
            // Doc 39 cut IN.7 (§4.11): a part output is commissioned in the escrow first.
            if c.owed.is_none()
                && let Some(source) = untraced_part(ctx, lots)
            {
                commission_parts(ctx, c, id, source);
                return;
            }
            if c.house {
                house_collect(ctx, c, &facility, lots);
                return;
            }
            charge_storage(ctx, c, &facility, payee, lots, now);
        }
        WorkOrderState::Cancelled | WorkOrderState::Failed => {
            // A facility's cancel of a stale order (doc 48 §4.3) forfeits nothing.
            let forfeit = *order.state() == WorkOrderState::Cancelled && !c.stale;
            let _ = mush_industry::money::settle_booking(ctx, c.id, payee.filter(|_| forfeit));
            return_bill(ctx, c, &facility, lots);
        }
        WorkOrderState::Running
        | WorkOrderState::Interrupted { .. }
        | WorkOrderState::Ready
        | WorkOrderState::AwaitingApproval { .. } => {
            // Security hardening CRIT-20: ensure any unheld yard design parts (such as the final
            // `+yard/buy` lot that completed the bill) are locked under `tacsim.works/{id}`.
            owe_hold_yard_parts(ctx, c, lots);
        }
    }
}

/// Lock any unheld design-part lots standing in a `Front::Yard` escrow under
/// `tacsim.works/{id}` (CRIT-20).
fn owe_hold_yard_parts(ctx: &mut Ctx<'_>, c: &mut WorksContract, lots: Option<&LotLines>) {
    if c.front != Front::Yard || c.owed.is_some() {
        return;
    }
    let Some(lots) = lots else {
        return;
    };
    let unheld_parts: LotLines = lots
        .iter()
        .filter(|(lot, good, _)| {
            crate::port_tick::is_part(good)
                && handles(ctx.w).is_some_and(|(_, inventory)| {
                    matches!(ctx.action_state(&inventory.lot_holds, lot), Ok(None))
                })
        })
        .cloned()
        .collect();
    if unheld_parts.is_empty() {
        return;
    }
    let (requester, escrow) = (c.requester, c.escrow());
    if let Err(error) = owe(
        ctx,
        c,
        requester,
        (escrow, escrow),
        (Vec::new(), unheld_parts),
        Then::Held,
    ) {
        tracing::warn!(
            contract = c.id,
            %error,
            "tacsim: yard design parts could not be held in escrow"
        );
    }
}

/// **An untraced part lot** among `lots` (doc 39 cut IN.7): a part good with no provenance
/// row, which is a part recipe's delivery before its commission.
fn untraced_part(
    ctx: &impl Reads,
    lots: &[(LotId, CanonicalId, u64)],
) -> Option<(LotId, CanonicalId, u64)> {
    lots.iter()
        .find(|(lot, good, _)| {
            crate::port_tick::is_part(good)
                && matches!(crate::port::bay_work::act::provenance(ctx, *lot), Ok(None))
        })
        .cloned()
}

/// **The part commission** (doc 39 cut IN.7, §4.11; IN.2's act): the order's delivered part
/// lot is consumed by its `workorder.output` lineage and laid back in the escrow as one lot a
/// unit at grade 9, each with its `Manufactured` row, in one bundle under the facility's bay
/// ledger. The bay's arm (which runs before this one) submits it on the next fire and replays
/// it after a restart, so it lands once; until it lands the escrow holds no fittable part and
/// `/collect` is settling.
fn commission_parts(
    ctx: &mut Ctx<'_>,
    c: &WorksContract,
    order: u64,
    (lot, good, units): (LotId, CanonicalId, u64),
) {
    let Some(definition) = crate::port::stock::part_row_of(ctx.w, &good) else {
        tracing::warn!(
            contract = c.id,
            good = good.as_str(),
            "tacsim: a made part has no row"
        );
        return;
    };
    let facility = c.facility;
    let owed = crate::port::bay_work::owe_commission(
        ctx,
        facility,
        c.requester,
        VaultId(c.id),
        (lot, &good, units),
        crate::port::bay_work::act::CommissionSource::WorkOrder { order },
        |lot| crate::port::bay_work::act::PartProvenance {
            lot,
            definition: definition.clone(),
            condition: mush_tactics::field_ops::ComponentCondition::Intact,
            legality: mush_tactics::field_ops::ProvenanceLegalityStatus::CleanTitle,
            fitted_into: None,
            origin: crate::port::bay_work::act::PartOrigin::Manufactured { order, facility },
        },
    );
    match owed {
        Ok(_) => {}
        // The facility's ledger owes another order's commission: this one waits a fire.
        Err(error) if error == crate::port::bay_work::SETTLING => {}
        Err(error) => {
            tracing::warn!(contract = c.id, %error, "tacsim: a made part was not commissioned");
        }
    }
}

/// The contract's work order: the requester's order whose source is the escrow (a walk of the
/// work-order family; a contract binds once). `None` when its draft has not landed.
///
/// # Errors
///
/// As [`walk`]'s.
fn bind(ctx: &Ctx<'_>, c: &WorksContract) -> Result<Option<u64>, String> {
    let (industry, _) = handles(ctx.w).ok_or_else(|| unread(ORDER_DARK, &"no industry cell"))?;
    let requester = PrincipalId::Object(c.requester);
    walk(
        |after| ctx.scan_action_state(&industry.work_orders, after, LOT_PAGE),
        |order| {
            (order.requester() == &requester && order.material_source() == Some(c.escrow()))
                .then(|| order.id().0)
        },
    )
}

/// **The work order that still delivers into `vault`**, if any (doc 53c §3.19). A draft counts: only
/// drafting asks for a live vault, and neither the submission nor the delivery asks again.
///
/// # Errors
///
/// As [`walk`]'s.
pub(crate) fn open_order_into(
    ctx: &impl Reads,
    vault: VaultId,
) -> Result<Option<&WorkOrder>, String> {
    let (industry, _) =
        handles(ctx.world()).ok_or_else(|| unread(ORDER_DARK, &"no industry cell"))?;
    walk(
        |after| ctx.page(&industry.work_orders, after, LOT_PAGE),
        |order| {
            (order.destination().endpoint() == EndpointRef(vault) && !order.state().is_terminal())
                .then_some(order)
        },
    )
}

/// **The ore body whose extraction still delivers into `vault`**, if any (doc 53c §3.19): only the
/// start of a run asks for a live vault, and no cycle asks again.
///
/// # Errors
///
/// As [`walk`]'s.
pub(crate) fn running_extraction_into(
    ctx: &impl Reads,
    vault: VaultId,
) -> Result<Option<OreDepositId>, String> {
    let (industry, _) =
        handles(ctx.world()).ok_or_else(|| unread(ORDER_DARK, &"no industry cell"))?;
    walk(
        |after| ctx.page(&industry.runs, after, LOT_PAGE),
        |run| {
            (run.facility_endpoint() == EndpointRef(vault) && run.state() == RunState::Running)
                .then(|| run.deposit())
        },
    )
}

/// A cancelled or failed order's escrow back to the requester's docked hold (the house's to its
/// stores); with nothing in it, the contract closes.
fn return_bill(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    facility: &FacilityRecord,
    lots: Option<&LotLines>,
) {
    let (Some(lots), Ok(goods), Ok(state)) = (lots, escrow_goods(ctx, c), order_state(ctx, c))
    else {
        return;
    };
    let failed = state == Some(WorkOrderState::Failed);
    if goods.is_empty() && lots.is_empty() {
        close(
            ctx,
            c,
            if failed {
                Close::Failed
            } else {
                Close::Cancelled
            },
        );
        return;
    }
    let to = if c.house {
        stores(ctx, facility).ok().map(EndpointRef)
    } else {
        port_of(ctx.w, facility)
            .and_then(|entry| docked_hold(ctx.w, c.requester, &entry, false).ok())
    };
    // No hold docked: the bill waits in the escrow for `/collect`.
    let Some(to) = to else {
        return;
    };
    let (by, escrow) = (c.requester, c.escrow());
    let bundle = (goods, lots.clone());
    let _ = owe(ctx, c, by, (escrow, to), bundle, Then::Returned);
}

fn fail_back(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    facility: &FacilityRecord,
    lots: Option<&LotLines>,
) {
    let (Some(lots), Ok(goods)) = (lots, escrow_goods(ctx, c)) else {
        return;
    };
    if goods.is_empty() && lots.is_empty() {
        close(ctx, c, Close::Failed);
        return;
    }
    let to = port_of(ctx.w, facility)
        .and_then(|entry| docked_hold(ctx.w, c.requester, &entry, false).ok());
    match to {
        Some(to) => {
            let (by, escrow) = (c.requester, c.escrow());
            let bundle = (goods, lots.clone());
            let _ = owe(ctx, c, by, (escrow, to), bundle, Then::Returned);
        }
        None => put(ctx, c),
    }
}

fn port_of(w: &World, facility: &FacilityRecord) -> Option<CanonicalId> {
    let at = w.get(facility.object()).and_then(|o| o.location);
    crate::port::market::ports(w)
        .into_iter()
        .find(|(entry, def, _)| {
            // Doc 39 cut IN.5: or the port's authored works room is the facility itself.
            at.is_some_and(|at| crate::port::market::port_rooms(w, def).contains(&at))
                || crate::port::plant::works_room(w, entry, def).ok().flatten()
                    == Some(facility.object())
                // Doc 39 cut IN.10: or its authored yard room (IN.9's row) is.
                || crate::port::plant::block_room(w, entry, def, Front::Yard.word())
                    .ok()
                    .flatten()
                    == Some(facility.object())
        })
        .map(|(entry, ..)| entry)
}

/// A house order's output into the house's stores (the arm collects its own, §4.12).
fn house_collect(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    facility: &FacilityRecord,
    lots: &LotLines,
) {
    let Ok(stores) = stores(ctx, facility) else {
        return;
    };
    let Ok(goods) = escrow_goods(ctx, c) else {
        return;
    };
    if goods.is_empty() && lots.is_empty() {
        close(ctx, c, Close::Collected);
        return;
    }
    let (by, escrow) = (c.requester, c.escrow());
    let _ = owe(
        ctx,
        c,
        by,
        (escrow, EndpointRef(stores)),
        (goods, lots.clone()),
        Then::Collected,
    );
}

/// **Storage** (§4.12): after 28 IC days uncollected, a slot-day a day from the payer's account
/// to the facility; an account that cannot pay loses the goods to the facility's stores.
fn charge_storage(
    ctx: &mut Ctx<'_>,
    c: &mut WorksContract,
    facility: &FacilityRecord,
    payee: Option<AccountId>,
    lots: &LotLines,
    now: i64,
) {
    // A slot-day is the booking fee, pinned at booking (doc 48e, production G24); a house order
    // books none, and pays the live one.
    let pinned = (c.booking_minor > 0).then_some(c.booking_minor);
    let (Some(delivered), Some(payee), Some(day_fee)) = (
        c.delivered_ic,
        payee,
        pinned.or_else(|| facility.booking_fee_minor()),
    ) else {
        return;
    };
    let due = now
        .saturating_sub(delivered)
        .saturating_sub(STORAGE_GRACE_SECS);
    if due < DAY_SECS {
        return;
    }
    let days = u32::try_from(due / DAY_SECS).unwrap_or(u32::MAX);
    let mut charged = false;
    while c.storage_days < days {
        let day = c.storage_days.saturating_add(1);
        match mush_industry::money::charge_storage(
            ctx,
            (c.id, day),
            &c.payer,
            AccountId(c.account),
            payee,
            day_fee,
        ) {
            Ok(()) => {
                c.storage_days = day;
                charged = true;
            }
            Err(error) if error.is_transient() => break,
            Err(_) => {
                // The account ran dry: the facility takes the goods.
                let Ok(stores) = stores(ctx, facility) else {
                    break;
                };
                let Ok(goods) = escrow_goods(ctx, c) else {
                    break;
                };
                ctx.out.info(
                    c.requester,
                    format!(
                        "Order {}: storage went unpaid, and the {} has taken the goods.",
                        c.id,
                        c.front.word()
                    ),
                );
                if goods.is_empty() && lots.is_empty() {
                    close(ctx, c, Close::Seized);
                } else {
                    let (by, escrow) = (c.requester, c.escrow());
                    let _ = owe(
                        ctx,
                        c,
                        by,
                        (escrow, EndpointRef(stores)),
                        (goods, lots.clone()),
                        Then::Seized,
                    );
                }
                return;
            }
        }
    }
    if charged {
        put(ctx, c);
    }
}

// ---- registration -------------------------------------------------------------------------

/// The capabilities the works reads its ledger through, and the action when it registered.
#[derive(Clone, Debug)]
pub struct WorksHandles {
    /// The registered action; `None` on a roster without the inventory cell.
    pub action: Option<DefinitionRef>,
    /// `tacsim.works_ledger`.
    pub ledgers: StateFamilyHandle<u64, WorksLedger>,
}

fn mod_error(e: impl std::fmt::Display) -> ModError {
    ModError::msg(e.to_string())
}

fn descriptor(kind: &str, id: &str, payload: Value) -> Result<DefinitionDescriptor, ModError> {
    DefinitionDescriptor::new(
        DefinitionKind::new(kind).map_err(mod_error)?,
        DefinitionId::new(id).map_err(mod_error)?,
        1,
        payload,
    )
    .map_err(mod_error)
}

/// The outcome's descriptor.
///
/// # Errors
///
/// A descriptor that does not build.
pub fn outcome_descriptor() -> Result<DefinitionDescriptor, ModError> {
    descriptor(
        "outcome",
        WORKS_OUTCOME,
        json!({"format":1,"fields":["actor","contract","act"]}),
    )
}

/// The action's descriptor.
///
/// # Errors
///
/// The outcome unregistered, or a descriptor that does not build.
pub fn action_descriptor(
    outcomes: &BTreeMap<String, DefinitionRef>,
) -> Result<DefinitionDescriptor, ModError> {
    let outcome = outcomes
        .get(WORKS_OUTCOME)
        .cloned()
        .ok_or_else(|| ModError::msg("the works move's outcome did not register"))?;
    descriptor(
        "action",
        WORKS_ACTION,
        json!({"format":1,"subject":"self_actor","targets":0,"family":WORKS_FAMILY}),
    )
    .map(|d| d.with_references(vec![outcome]))
}

/// **Register the ledger family, the provider and the handles** — the family unconditionally,
/// the provider only with the inventory cell (the mill's rule).
///
/// # Errors
///
/// Any registration the registrar refuses.
pub(crate) fn register(
    reg: &mut Registrar<'_>,
    actions: &BTreeMap<String, DefinitionRef>,
    outcomes: &BTreeMap<String, DefinitionRef>,
    inventory: Option<&InventoryFamilies>,
) -> Result<(), ModError> {
    use crate::port::families::family_descriptor;
    let ledgers = reg.state_family::<u64, WorksLedger, _, _, _, _>(
        family_descriptor(
            WORKS_FAMILY,
            "tacsim.works_ledger_key.v1",
            "tacsim.works_ledger",
        )?,
        |key: &u64| Ok(key.to_string()),
        |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
        |value: &WorksLedger| {
            if value.acts == 0 {
                Err("a works ledger records one landed move".to_owned())
            } else {
                Ok(())
            }
        },
        |value: &WorksLedger| serde_json::to_value(value).map_err(|e| e.to_string()),
    )?;
    let action = match (actions.get(WORKS_ACTION), inventory) {
        (Some(action), Some(inventory)) => {
            let outcome = outcomes
                .get(WORKS_OUTCOME)
                .cloned()
                .ok_or_else(|| ModError::msg("the works move's outcome did not register"))?;
            reg.action_provider(
                action.clone(),
                WorksProvider {
                    action: action.clone(),
                    outcome,
                    ledgers: ledgers.clone(),
                    inventory: inventory.clone(),
                },
            )?;
            Some(action.clone())
        }
        _ => None,
    };
    reg.state(WorksHandles { action, ledgers });
    Ok(())
}

// ---- the provider ---------------------------------------------------------------------------

/// **`tacsim_works`**: one owed goods move of one contract, landed once under its ordinal.
struct WorksProvider {
    action: DefinitionRef,
    outcome: DefinitionRef,
    ledgers: StateFamilyHandle<u64, WorksLedger>,
    inventory: InventoryFamilies,
}

fn invalid() -> mush_core::ActionError {
    port_error(
        ActionErrorCode::InvalidRequest,
        "the works move is self-scoped, takes no targets and names one contract and its act",
    )
}

fn parameters(
    invocation: &ActionInvocation,
) -> Result<(&Map<String, Value>, u64, u32), mush_core::ActionError> {
    if invocation.subject() != &PerceivedRef::SelfActor || !invocation.targets().is_empty() {
        return Err(invalid());
    }
    let parameters = invocation.parameters().as_object().ok_or_else(invalid)?;
    let contract = parameters
        .get("contract")
        .and_then(Value::as_u64)
        .ok_or_else(invalid)?;
    let act = parameters
        .get("act")
        .and_then(Value::as_u64)
        .and_then(|a| u32::try_from(a).ok())
        .filter(|a| *a > 0)
        .ok_or_else(invalid)?;
    Ok((parameters, contract, act))
}

/// Server-derived data carried on a `tacsim_works` offer for one actor.
struct OwedOffer {
    rows: Map<String, Value>,
    plans: Map<String, Value>,
    /// For `Then::Commissioned`, the required design parts map keyed by contract id (CRIT-20).
    required: Map<String, Value>,
    /// For moves targeting an open `Front::Yard` escrow, the target yard contract id whose
    /// `works_lot_holder` locks incoming part lots (CRIT-20).
    hold_parts: Map<String, Value>,
}

/// Required design parts for a `Then::Commissioned` contract, read from its commission record
/// (or its recipe's kit output).
fn required_parts_for_contract(w: &World, c: &WorksContract) -> Option<BTreeMap<CanonicalId, u64>> {
    let design = crate::port::commission::commission(w, c.id)
        .map(|record| record.design.clone())
        .or_else(|| {
            recipes()
                .catalog(w)
                .into_iter()
                .find_map(|(recipe, pinned)| {
                    (recipe.pack() == &c.pack
                        && recipe.id() == &c.recipe
                        && recipe.version() == c.version)
                        .then(|| {
                            pinned.outputs().iter().find_map(|line| {
                                crate::port::commission::design_of_kit(line.commodity())
                            })
                        })
                        .flatten()
                })
        })?;
    design_parts_map(w, &design)
}

/// The moves `actor` owes, keyed by contract, and the hold plans, required commission parts, and
/// yard part-hold targets of their destinations — derived from the store at projection, never from
/// the submitter.
fn owed_rows(w: &World, actor: ObjId) -> OwedOffer {
    let mut rows = Map::new();
    let mut plans = Map::new();
    let mut required = Map::new();
    let mut hold_parts = Map::new();
    // A closed order owes nothing.
    for c in open_contracts(w) {
        if rows.len() >= MAX_OFFER_ROWS {
            break;
        }
        let Some(owed) = c.owed.as_ref().filter(|o| o.by == actor) else {
            continue;
        };
        if let Ok(value) = serde_json::to_value(owed) {
            let key = c.id.to_string();
            if let Some(plan) = PortCapacity.plan(w, EndpointRef(VaultId(owed.to))) {
                plans.insert(key.clone(), plan.0);
            }
            if owed.then == Then::Commissioned
                && let Some(parts) = required_parts_for_contract(w, c)
                && let Ok(parts_val) = serde_json::to_value(parts)
            {
                required.insert(key.clone(), parts_val);
            }
            if !matches!(owed.then, Then::Commissioned | Then::Pooled | Then::Held)
                && open_contract(w, owed.to)
                    .is_ok_and(|to| to.is_some_and(|target| target.front == Front::Yard))
            {
                hold_parts.insert(key.clone(), json!(owed.to));
            }
            rows.insert(key, value);
        }
    }
    // Doc 39 cut IN.5: a works' house purchase in flight, keyed by its stores vault (a vault id,
    // so never an escrow's), its destination the ungoverned stores.
    for (stores, owed) in crate::port::supply::owed_moves(w, actor) {
        if rows.len() >= MAX_OFFER_ROWS {
            break;
        }
        if let Ok(value) = serde_json::to_value(&owed) {
            rows.insert(stores.to_string(), value);
        }
    }
    // Doc 39 cut IN.10: a house ferry's stores move into her hold, keyed by the hold's vault,
    // governed by the hold's capacity.
    for (hold, owed) in crate::port::pools::owed_moves(w, actor) {
        if rows.len() >= MAX_OFFER_ROWS {
            break;
        }
        if let Ok(value) = serde_json::to_value(&owed) {
            if let Some(plan) = PortCapacity.plan(w, EndpointRef(VaultId(hold))) {
                plans.insert(hold.to_string(), plan.0);
            }
            rows.insert(hold.to_string(), value);
        }
    }
    OwedOffer {
        rows,
        plans,
        required,
        hold_parts,
    }
}

impl WorksProvider {
    /// The destination's room, by the plan the offer carried (a hold the offer carried none for
    /// is ungoverned). Accumulates a multi-good batch overlay across `incoming` so concurrent
    /// commodities in one move cannot bypass compartment capacity (security hardening HIGH-53).
    fn room_for(
        &self,
        txn: &mut ActionTxn<'_>,
        plan: Option<&Value>,
        to: EndpointRef,
        incoming: &BTreeMap<CanonicalId, u64>,
    ) -> Result<(), mush_core::ActionError> {
        let Some(plan) = plan else {
            return Ok(());
        };
        let plan = CapacityPlan(plan.clone());
        let mut staged: BTreeMap<CanonicalId, u64> = BTreeMap::new();
        for (good, quantity) in incoming {
            let mut read = |g: &CanonicalId| {
                let pooled = self
                    .inventory
                    .pool(txn, to, g)
                    .map(|pool| pool.map_or(0, |pool| pool.quantity))
                    .map_err(|_| mush_market::CapacityReadError)?;
                // Doc 48e (48c #6, 48d C-03): every good's lots take room, a divisible one's too.
                let held = self
                    .inventory
                    .lot_quantity(txn, to, g)
                    .map(|lots| pooled.saturating_add(lots))
                    .map_err(|_| mush_market::CapacityReadError)?;
                Ok(held.saturating_add(staged.get(g).copied().unwrap_or(0)))
            };
            PortCapacity
                .check(&plan, good, *quantity, &mut read)
                .map_err(|refusal| match refusal {
                    CapacityRefusal::Refused { .. } => port_error(
                        ActionErrorCode::ProviderRejected,
                        "the hold has no room for the goods",
                    ),
                    CapacityRefusal::Unreadable => port_error(
                        ActionErrorCode::ProviderRejected,
                        "the hold's room cannot be read",
                    ),
                })?;
            let slot = staged.entry(good.clone()).or_insert(0);
            *slot = slot.saturating_add(*quantity);
        }
        Ok(())
    }
}

impl ActionProvider for WorksProvider {
    fn validate_invocation(
        &self,
        invocation: &ActionInvocation,
    ) -> Result<(), mush_core::ActionError> {
        parameters(invocation).map(|_| ())
    }

    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &mush_core::LegalActionQuery,
        engine: &mush_core::Engine,
    ) -> Result<Option<ProviderOfferDraft>, mush_core::ActionError> {
        let SubjectKey::Object { id: subject } = query.truth_subject() else {
            return Ok(None);
        };
        if action != &self.action
            || query.actor() != *subject
            || query.projected_subject() != &PerceivedRef::SelfActor
        {
            return Ok(None);
        }
        let offer = owed_rows(&engine.world, query.actor());
        if offer.rows.is_empty() {
            return Ok(None);
        }
        let integrity = |message: &'static str| port_error(ActionErrorCode::Integrity, message);
        let definitions = engine
            .registry
            .definitions()
            .ok_or_else(|| integrity("the works move's definition registry is unavailable"))?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| integrity("the works move's guard registry is unavailable"))?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| integrity("the works move's definition guard is unavailable"))?;
        let integer =
            |id: &str, maximum: i64| -> Result<ProjectedParameter, mush_core::ActionError> {
                Ok(ProjectedParameter {
                    id: CanonicalId::new(id)
                        .map_err(|_| integrity("the works move's parameter id is invalid"))?,
                    required: true,
                    kind: ProjectedParameterKind::Integer {
                        minimum: 1,
                        maximum,
                    },
                })
            };
        Ok(Some(ProviderOfferDraft {
            fixed_parameters: json!({
                "rows": Value::Object(offer.rows),
                "plans": Value::Object(offer.plans),
                "required": Value::Object(offer.required),
                "hold_parts": Value::Object(offer.hold_parts),
                "now": engine.world.world_ic_now().at,
            }),
            parameters: ProjectedParameterSchema::new(vec![
                integer("contract", i64::MAX)?,
                integer("act", i64::from(u32::MAX))?,
            ])
            .map_err(|_| integrity("the works move's parameter schema is invalid"))?,
            targets: ProjectedTargetSchema::None,
            required_channels: Vec::new(),
            expires: None,
            presentation: mush_core::ActionPresentation::new(
                "tacsim-works",
                "Works escrow",
                "The works moves an order's goods between its escrow and a hold or its stores.",
            )
            .map_err(|_| integrity("the works move's presentation is invalid"))?,
            guards: guards
                .finish()
                .map_err(|_| integrity("the works move's offer guards are invalid"))?,
        }))
    }

    #[allow(clippy::too_many_lines)]
    fn prepare_authoritative(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
    ) -> Result<AuthoritativeActionOutput, mush_core::ActionError> {
        // 1. The row the offer carried.
        let (parameters, contract, act) = parameters(invocation)?;
        let owed: WorksAct = parameters
            .get("rows")
            .and_then(Value::as_object)
            .and_then(|rows| rows.get(&contract.to_string()))
            .cloned()
            .and_then(|row| serde_json::from_value(row).ok())
            .ok_or_else(invalid)?;
        owed.check().map_err(|_| invalid())?;
        let actor = invocation.actor();
        if owed.by != actor || owed.act != act {
            return Err(port_error(
                ActionErrorCode::Unauthorized,
                "that works move is not yours to submit",
            ));
        }
        // 2. The replay guard: only the ledger's next ordinal.
        let prior = txn
            .get(&self.ledgers, &contract)
            .map_err(|_| {
                port_error(
                    ActionErrorCode::Integrity,
                    "the works ledgers are unavailable",
                )
            })?
            .cloned();
        if prior.as_ref().is_some_and(|l| l.contract != contract) {
            return Err(port_error(
                ActionErrorCode::Integrity,
                "a works ledger is stored under another contract's key",
            ));
        }
        if prior.as_ref().map_or(Some(1), |l| l.acts.checked_add(1)) != Some(act) {
            return Err(port_error(
                ActionErrorCode::Conflict,
                "that works move has already landed",
            ));
        }
        // 3. The move.
        let refused =
            |message: &'static str| port_error(ActionErrorCode::ProviderRejected, message);
        if owed.then == Then::Commissioned {
            self.consume(txn, parameters, contract, &owed)?;
            return self.landed(invocation, txn, (contract, act), prior.is_some());
        }
        let from = EndpointRef(VaultId(owed.from));
        let to = EndpointRef(VaultId(owed.to));
        // Security hardening CRIT-20: lock unheld design-part lots already in a yard escrow.
        if owed.then == Then::Held {
            let holder = works_lot_holder(contract);
            for lot in &owed.lots {
                let record = txn
                    .get(&self.inventory.lots, lot)
                    .map_err(|_| refused("a lot cannot be read"))?
                    .cloned()
                    .filter(|l| l.endpoint() == from)
                    .ok_or_else(|| refused("a lot is no longer in the escrow"))?;
                if !crate::port_tick::is_part(record.commodity()) {
                    return Err(refused("only design parts are held in a yard escrow"));
                }
                let held = self
                    .inventory
                    .lot_hold(txn, *lot)
                    .map_err(|_| refused("a lot's hold cannot be read"))?;
                if held.is_none() {
                    self.inventory
                        .hold_lot(txn, from, *lot, &holder)
                        .map_err(|_| refused("a part lot could not be held in escrow"))?;
                }
            }
            return self.landed(invocation, txn, (contract, act), prior.is_some());
        }
        // Doc 39 cut IN.5: a pooling act dissolves each bulk lot where it lies; nothing moves.
        if owed.then == Then::Pooled {
            let mut goods = BTreeSet::new();
            for lot in &owed.lots {
                let record = txn
                    .get(&self.inventory.lots, lot)
                    .map_err(|_| refused("a lot cannot be read"))?
                    .cloned()
                    .filter(|l| l.endpoint() == from)
                    .ok_or_else(|| refused("a lot is no longer where the act names it"))?;
                if crate::port_tick::is_part(record.commodity())
                    || !goods.insert(record.commodity().clone())
                {
                    return Err(refused("only one bulk lot a good is pooled in one act"));
                }
                self.inventory
                    .dissolve(txn, from, *lot)
                    .map_err(|_| refused("a lot could not be pooled"))?;
            }
        }
        let mut incoming: BTreeMap<CanonicalId, u64> = BTreeMap::new();
        let mut lots = Vec::with_capacity(owed.lots.len());
        let moving: &[LotId] = if owed.then == Then::Pooled {
            &[]
        } else {
            owed.lots.as_slice()
        };
        for lot in moving {
            let record = txn
                .get(&self.inventory.lots, lot)
                .map_err(|_| refused("a lot cannot be read"))?
                .cloned()
                .filter(|l| l.endpoint() == from)
                .ok_or_else(|| refused("a lot is no longer where the move names it"))?;
            let slot = incoming.entry(record.commodity().clone()).or_insert(0);
            *slot = slot.saturating_add(record.quantity());
            lots.push(record);
        }
        for row in &owed.goods {
            let slot = incoming.entry(row.good.clone()).or_insert(0);
            *slot = slot.saturating_add(row.units);
        }
        self.room_for(
            txn,
            parameters
                .get("plans")
                .and_then(Value::as_object)
                .and_then(|plans| plans.get(&contract.to_string())),
            to,
            &incoming,
        )?;
        if !owed.goods.is_empty() {
            let mut moves: Vec<(CanonicalId, u64)> = Vec::with_capacity(owed.goods.len());
            for row in &owed.goods {
                let available = self
                    .inventory
                    .available(txn, from, &row.good)
                    .map_err(|_| refused("the goods cannot be read"))?;
                if available < row.units {
                    return Err(refused("the goods are no longer there to move"));
                }
                moves.push((row.good.clone(), row.units));
            }
            if moves.len() == 1 {
                let (good, units) = &moves[0];
                self.inventory
                    .transfer(txn, from, to, good, *units)
                    .map_err(|_| refused("the goods could not be moved"))?;
            } else {
                self.inventory
                    .transfer_many(txn, from, to, &moves)
                    .map_err(|_| refused("the goods could not be moved"))?;
            }
        }
        // A part moves as its lot; a bulk lot is pooled first (`Then::Pooled`: a bundle
        // mutates a pool's tally once, so it cannot be moved and dissolved in one act).
        // Doc 38a/b F-17: a hull kit is never pooled either; the seizure takes it as its lot.
        if lots.iter().any(|lot| {
            !crate::port_tick::is_part(lot.commodity())
                && !(owed.then == Then::Seized && crate::port::commission::is_kit(lot.commodity()))
        }) {
            return Err(refused("a bulk lot is pooled before it moves"));
        }
        // Doc 39 cut IN.7 + CRIT-20: release this contract's own escrow lot-holds when moving
        // lots out (e.g. return/seize/carry), relocate together, then hold incoming part lots
        // inside a target yard escrow (avoiding double-writing `lot_holds` for lots just released
        // in this same bundle; `step` holds carried lots on the next tick).
        let ids: Vec<LotId> = lots.iter().map(mush_inventory::Lot::id).collect();
        let mut released = BTreeSet::new();
        if !ids.is_empty() {
            let mine = works_lot_holder(contract);
            for lot_id in &ids {
                let held_here = self
                    .inventory
                    .lot_hold(txn, *lot_id)
                    .map_err(|_| refused("a lot's hold cannot be read"))?
                    .is_some_and(|hold| hold.holder() == mine && hold.endpoint() == from);
                if held_here {
                    self.inventory
                        .release_lot(txn, *lot_id, &mine)
                        .map_err(|_| refused("a lot's escrow hold could not be released"))?;
                    released.insert(*lot_id);
                }
            }
            self.inventory
                .relocate_lots(txn, &ids, from, to)
                .map_err(|_| refused("a lot could not be moved"))?;
            if let Some(target_contract) = parameters
                .get("hold_parts")
                .and_then(Value::as_object)
                .and_then(|map| map.get(&contract.to_string()))
                .and_then(Value::as_u64)
            {
                let target_holder = works_lot_holder(target_contract);
                for lot in &lots {
                    if crate::port_tick::is_part(lot.commodity()) && !released.contains(&lot.id()) {
                        self.inventory
                            .hold_lot(txn, to, lot.id(), &target_holder)
                            .map_err(|_| refused("a part lot could not be held in escrow"))?;
                    }
                }
            }
        }
        self.landed(invocation, txn, (contract, act), prior.is_some())
    }
}

impl WorksProvider {
    /// **Doc 39 cut IN.9 & CRIT-20**: the commission's consumption — exactly one hull kit with
    /// `workorder.output` lineage AND every required design part named by the offer's server-fixed
    /// `required` table, all present in the escrow, releasing this contract's own escrow lot-holds
    /// and consuming every lot atomically in one bundle.
    fn consume(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &Map<String, Value>,
        contract: u64,
        owed: &WorksAct,
    ) -> Result<(), mush_core::ActionError> {
        let refused =
            |message: &'static str| port_error(ActionErrorCode::ProviderRejected, message);
        let required: BTreeMap<CanonicalId, u64> = parameters
            .get("required")
            .and_then(Value::as_object)
            .and_then(|map| map.get(&contract.to_string()))
            .cloned()
            .and_then(|value| serde_json::from_value(value).ok())
            .ok_or_else(|| refused("the commission's required design parts are unavailable"))?;
        let escrow = EndpointRef(VaultId(owed.from));
        let mut lots = Vec::with_capacity(owed.lots.len());
        let mut seen = BTreeSet::new();
        let mut kits = 0_usize;
        let mut found_parts: BTreeMap<CanonicalId, u64> = BTreeMap::new();
        for lot in &owed.lots {
            if !seen.insert(*lot) {
                return Err(refused("a commission lists each lot once"));
            }
            let record = txn
                .get(&self.inventory.lots, lot)
                .map_err(|_| refused("a lot cannot be read"))?
                .cloned()
                .filter(|l| l.endpoint() == escrow)
                .ok_or_else(|| refused("a lot is no longer in the escrow"))?;
            if crate::port::commission::is_kit(record.commodity()) {
                if !matches!(record.lineage(), mush_inventory::Lineage::Origin { source }
                    if source.provider == "industry" && source.kind == "workorder.output")
                {
                    return Err(refused("the kit did not come from a work order"));
                }
                kits = kits.saturating_add(1);
            } else {
                let slot = found_parts.entry(record.commodity().clone()).or_insert(0);
                *slot = slot.saturating_add(record.quantity());
            }
            lots.push(record);
        }
        if kits != 1 {
            return Err(refused("a commission consumes exactly one hull kit"));
        }
        if found_parts != required {
            return Err(refused(
                "the escrow does not carry every required part for the hull commission",
            ));
        }
        let mine = works_lot_holder(contract);
        for lot in &lots {
            let held_here = self
                .inventory
                .lot_hold(txn, lot.id())
                .map_err(|_| refused("a lot's hold cannot be read"))?
                .is_some_and(|hold| hold.holder() == mine && hold.endpoint() == escrow);
            if held_here {
                self.inventory
                    .release_lot(txn, lot.id(), &mine)
                    .map_err(|_| refused("a part's escrow hold could not be released"))?;
            }
        }
        self.inventory
            .consume_products(txn, &lots)
            .map_err(|_| refused("a lot could not be consumed"))?;
        Ok(())
    }

    /// The ledger and the outcome of a landed move.
    fn landed(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
        (contract, act): (u64, u32),
        prior: bool,
    ) -> Result<AuthoritativeActionOutput, mush_core::ActionError> {
        let actor = invocation.actor();
        // 4. The ledger.
        let ledger = WorksLedger {
            contract,
            acts: act,
        };
        let staged = if prior {
            txn.replace(&self.ledgers, &contract, ledger)
        } else {
            txn.insert(&self.ledgers, &contract, ledger)
        };
        staged.map_err(|_| {
            port_error(ActionErrorCode::Integrity, "the works ledger did not stage")
        })?;
        // 5. The outcome.
        let outcome = RulesValue::new(
            self.outcome.clone(),
            json!({"actor": actor.0, "contract": contract, "act": act}),
        )
        .map_err(|_| {
            port_error(
                ActionErrorCode::BoundsExceeded,
                "the works move's outcome exceeds canonical bounds",
            )
        })?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn act() -> WorksAct {
        WorksAct {
            act: 1,
            by: ObjId(5),
            from: 10,
            to: 11,
            goods: vec![Goods {
                good: CanonicalId::new("structural_alloys").expect("an id"),
                units: 3,
            }],
            lots: Vec::new(),
            then: Then::Supplied,
            tries: 1,
        }
    }

    /// **B-552: a house's agent is told that a record does not read.** An unread contract is not a
    /// closed one, which it would book again, and goods on their way out of a storefront are not
    /// counted as gone or as still there while the move's ledger does not read.
    #[test]
    fn b552_an_unread_contract_is_not_closed_and_an_unread_move_not_landed() {
        let mut tw = crate::port_feed_wire::test_rig::wired_world();
        let mut closed = json!({ "requester": 5, "closed": Close::Seized });
        let w = tw.world_mut();
        let store = w.module_state_mut::<TacsimStore>().expect("the store");
        for id in [1, 2] {
            let dark = DarkContract::of(&closed);
            assert_eq!(dark.closed, id == 1);
            store.works.insert(id, WorksState::Unreadable(dark));
            closed["closed"] = json!("somehow");
        }
        w.module_state_mut::<crate::port_tick::PortTickState>()
            .expect("the tick's state")
            .supply_owed
            .insert(9, act());
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let ctx = Ctx {
            w: &mut engine.world,
            actor: ObjId(5),
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        for id in [1, 2] {
            assert_eq!(open_contract(ctx.w, id), Err(ORDER_DARK.to_owned()));
        }
        assert_eq!(open_contract(ctx.w, 3), Ok(None));
        let good = CanonicalId::new("structural_alloys").expect("an id");
        assert_eq!(crate::port::supply::moving(&ctx, 77, &good), Ok(0));
        assert!(crate::port::supply::moving(&ctx, 10, &good).is_err());
    }

    /// **The arm's cost**: one fire walks the lots once for all its orders, stops where it has found
    /// theirs, and does not walk at all for escrows that hold none. One whose count does not read is
    /// left out, and is not taken for an empty one.
    #[test]
    fn a_fire_walks_the_lots_once_for_every_order() {
        let mut tw = crate::port_feed_wire::test_rig::wired_world();
        let lots = handles(tw.world()).expect("the families").1.lots;
        let at = |vault: u64| EndpointRef(VaultId(vault));
        for (id, vault) in [
            (1, 1),
            (2, 1),
            (3, 10),
            (4, 1),
            (5, 11),
            (6, 10),
            (7, 1),
            (8, 1),
        ] {
            let lot = Lot::new(
                LotId(id),
                at(vault),
                CanonicalId::new("fittings").expect("an id"),
                1,
                mush_inventory::Grade::new(1).expect("a grade"),
                mush_inventory::Lineage::Origin {
                    source: mush_economy::ExternalRef {
                        provider: "test".into(),
                        kind: "lot".into(),
                        id: id.to_string().into(),
                        revision: None,
                    },
                },
                0,
            )
            .expect("a lot");
            crate::port_feed_wire::test_rig::commit(&mut tw, &lots, &LotId(id), lot)
                .expect("the lot");
        }
        let state = tw.engine().action_state();
        let read = |escrows: &[u64]| {
            let mut pages = 0;
            let found = lots_in_each(
                escrows.iter().map(|vault| at(*vault)),
                MAX_MOVE_LOTS,
                |escrow| match escrow.0.0 {
                    10 => Ok(2),
                    11 => Ok(1),
                    12 => Ok(0),
                    _ => Err(ModuleActionStateReadError::Unavailable),
                },
                |_, _| None,
                |after| {
                    pages += 1;
                    Ok(state.scan_family(&lots, after, 2)?)
                },
            );
            let found: Vec<(u64, Vec<u64>)> = found
                .into_iter()
                .map(|(at, lots)| (at.0.0, lots.iter().map(|(lot, ..)| lot.0).collect()))
                .collect();
            (found, pages)
        };
        let all = vec![(10, vec![3, 6]), (11, vec![5]), (12, vec![])];
        assert_eq!(read(&[10, 11, 12, 13]), (all, 3));
        assert_eq!(read(&[12, 13]), (vec![(12, vec![])], 0));
    }

    #[test]
    fn in3_a_move_names_two_endpoints_an_ordinal_and_something() {
        assert!(act().check().is_ok());
        assert!(WorksAct { act: 0, ..act() }.check().is_err());
        assert!(WorksAct { to: 10, ..act() }.check().is_err());
        assert!(
            WorksAct {
                goods: Vec::new(),
                ..act()
            }
            .check()
            .is_err()
        );
        let wire = serde_json::to_value(act()).expect("serializes");
        assert_eq!(
            serde_json::from_value::<WorksAct>(wire).expect("reads back"),
            act()
        );
    }

    #[test]
    fn in3_storage_is_free_for_28_days_then_a_day_at_a_time() {
        assert_eq!(STORAGE_GRACE_SECS, 28 * DAY_SECS);
        assert_eq!(days_of(480), 20);
        assert_eq!(days_of(6), 1);
    }

    /// Each front's help names only its own verb, and every line holds the 120-column floor.
    #[test]
    fn works_and_yard_help_name_their_own_verb_and_hold_the_floor() {
        for (help, own, other) in [
            (WORKS_HELP, "+works", "+yard/"),
            (YARD_HELP, "+yard", "+works/"),
        ] {
            assert!(help.starts_with(own), "{help}");
            assert!(!help.contains(other), "{help}");
            for switch in WORKS_SWITCHES
                .iter()
                .filter(|s| own == "+yard" || **s != "fund")
            {
                assert!(help.contains(&format!("{own}/{switch}")), "{own}/{switch}");
            }
            for line in help.lines() {
                assert!(
                    line.chars().count() <= 120,
                    "{} columns: {line}",
                    line.chars().count()
                );
            }
        }
    }

    /// **CRIT-20**: `Then::Held` checks as an in-place escrow act, and `EscrowBuyScope` is
    /// strictly scoped and restores cleanly on drop.
    #[test]
    fn crit20_held_act_checks_and_escrow_buy_scope_restores() {
        let held = WorksAct {
            act: 1,
            by: ObjId(2),
            from: 10,
            to: 10,
            goods: Vec::new(),
            lots: vec![LotId(42)],
            then: Then::Held,
            tries: 1,
        };
        assert!(held.check().is_ok());
        assert!(
            WorksAct {
                to: 11,
                ..held.clone()
            }
            .check()
            .is_err(),
            "Then::Held must stay on one endpoint"
        );
        assert!(
            WorksAct {
                lots: Vec::new(),
                ..held
            }
            .check()
            .is_err(),
            "Then::Held must name at least one lot"
        );

        assert_eq!(ESCROW_BUY.with(Cell::get), None);
        {
            let _guard = allow_escrow_buy(ObjId(7), 99);
            assert_eq!(ESCROW_BUY.with(Cell::get), Some((ObjId(7), 99)));
        }
        assert_eq!(ESCROW_BUY.with(Cell::get), None);
    }
}
