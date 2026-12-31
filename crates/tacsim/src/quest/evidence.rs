//! Owner receipts for optional lessons. Conversation and display projections are
//! never evidence. Survey receipts share the successful act's transaction; paid
//! trade receipts are copied before the market's bounded history can be pruned.
use super::QuestReads;
use super::model::{CheckEvidence, Checkpoint, Objective, QuestKey, QuestRecord, Stamp};
use super::progress::{Progress, Stage};
use super::works::{self, WorksReceipt};
use crate::port::board::{label_of, unit_of};
use crate::port::executor::held_for_hauls;
use crate::port::ship::{Berth, berth_of, hold_vault, hull_view};
use crate::port::{coop, families::PortHandles};
use crate::port_tick::{Reads, read_held};
use crate::services::venue_name;
use crate::surface::act::site_name;
use crate::surface::excursion::{Act, ActKind};
use crate::surface::survey::SurveyRecord;
use mush_core::{
    ActionError, ActionErrorCode, ActionTxn, CanonicalId, Ctx, ModError, ModuleBootData, ModuleCtx,
    ModuleWrite, ObjId, Registrar, StateFamilyHandle, World,
};
use mush_economy::{
    ContractId, ContractState, CustodyRef, EconomicEvent, EconomyStore, TransactionId, VaultId,
};
use mush_inventory::record::EndpointRef;
use mush_market::{MarketStore, PaidKind, PaidLot, Quote};
use mush_org::PrincipalId;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use smol_str::SmolStr;
use std::collections::{BTreeMap, BTreeSet};

const SURVEY_FAMILY: &str = "tacsim.quest_survey_evidence";
const TRADE_PREFIX: &str = "tacsim:quest_trade:";
const MAX_WATCHES: usize = 128;
const MAX_TRADE_BOOKS: usize = 8_192;
pub(super) const MAX_CUMULATIVE_RECEIPTS: usize = 32;
const MAX_TRADE_BYTES: usize = 256 * 1024;

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SurveyReceipt {
    pub actor: ObjId,
    pub tv: ObjId,
    pub ordinal: u32,
    pub site: CanonicalId,
    pub mode: String,
    pub started_ic: i64,
    pub due_ic: i64,
    pub at_utc: i64,
}
impl SurveyReceipt {
    fn check(&self) -> Result<(), String> {
        if self.actor.0 == 0
            || self.tv.0 == 0
            || self.ordinal == 0
            || !matches!(self.mode.as_str(), "scan" | "sound")
            || self.site.as_str().len() > 128
            || self.due_ic <= self.started_ic
        {
            return Err("invalid completed survey receipt".into());
        }
        Ok(())
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct MineReceipt {
    pub actor: ObjId,
    pub tv: ObjId,
    pub ordinal: u32,
    pub site: CanonicalId,
    pub commodity: String,
    pub quantity: u64,
    pub due_ic: i64,
    pub at_utc: i64,
}
impl MineReceipt {
    fn check(&self) -> Result<(), String> {
        if self.actor.0 == 0
            || self.tv.0 == 0
            || self.ordinal == 0
            || self.quantity == 0
            || self.site.as_str().len() > 128
            || self.commodity.len() > 128
            || CanonicalId::new(&self.commodity).is_err()
        {
            return Err("invalid completed mining receipt".into());
        }
        Ok(())
    }
    /// Whether `actor` mined it between `accepted` and `checked`.
    fn between(&self, actor: ObjId, accepted: &Stamp, checked: &Stamp) -> bool {
        self.actor == actor
            && self.due_ic > accepted.at_ic
            && self.due_ic <= checked.at_ic
            && self.at_utc >= accepted.at_utc
            && self.at_utc <= checked.at_utc
    }
}

/// Separate slots preserve a completed scan when a later sounding completes.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SurveyEvidenceBook {
    pub schema: u16,
    pub actor: ObjId,
    pub scan: Option<SurveyReceipt>,
    pub sound: Option<SurveyReceipt>,
    /// Latest completed surface mining cycle per commodity (bounded to 16 commodities).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub mined: Vec<MineReceipt>,
}
impl SurveyEvidenceBook {
    pub fn check(&self) -> Result<(), String> {
        if self.schema != 1 || self.actor.0 == 0 || self.mined.len() > 16 {
            return Err("invalid survey evidence book".into());
        }
        for (mode, receipt) in [("scan", &self.scan), ("sound", &self.sound)] {
            if let Some(receipt) = receipt {
                receipt.check()?;
                if receipt.actor != self.actor || receipt.mode != mode {
                    return Err("survey evidence identity mismatch".into());
                }
            }
        }
        let mut commodities = BTreeSet::new();
        for receipt in &self.mined {
            receipt.check()?;
            if receipt.actor != self.actor || !commodities.insert(receipt.commodity.as_str()) {
                return Err("mining evidence identity mismatch".into());
            }
        }
        Ok(())
    }
    pub(crate) fn get(&self, mode: &str) -> Option<&SurveyReceipt> {
        match mode {
            "scan" => self.scan.as_ref(),
            "sound" => self.sound.as_ref(),
            _ => None,
        }
    }
    pub(crate) fn mined(&self, commodity: &str) -> Option<&MineReceipt> {
        self.mined.iter().find(|r| r.commodity == commodity)
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct TradeReceipt {
    pub actor: ObjId,
    pub quote: u64,
    pub contract: u64,
    pub transaction: u64,
    pub market: String,
    pub commodity: String,
    pub quantity: u64,
    /// The same real hold receives the purchase and supplies the sale.
    pub hold: u64,
    pub purchase: bool,
    pub accepted_at: i64,
    pub settled_at: i64,
}
impl TradeReceipt {
    fn check(&self) -> Result<(), String> {
        if self.actor.0 == 0
            || self.quantity == 0
            || self.market.len() > 128
            || CanonicalId::new(&self.market).is_err()
            || self.commodity.len() > 128
            || CanonicalId::new(&self.commodity).is_err()
            || self.accepted_at > self.settled_at
        {
            return Err("invalid paid trade receipt".into());
        }
        Ok(())
    }
    /// The same deal, or a part of it: it counts once.
    fn same_as(&self, other: &Self) -> bool {
        self.quote == other.quote
            || self.contract == other.contract
            || self.transaction == other.transaction
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "kind", rename_all = "snake_case", deny_unknown_fields)]
pub enum ObjectiveProof {
    CoopEnrolment {
        actor: ObjId,
        account: mush_core::AccountId,
        hull: ObjId,
        lease: u64,
        stake: u64,
    },
    Trade {
        purchase: TradeReceipt,
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        extra_purchases: Vec<TradeReceipt>,
        sale: TradeReceipt,
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        extra_sales: Vec<TradeReceipt>,
    },
    MarketPurchase {
        purchase: TradeReceipt,
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        extra_purchases: Vec<TradeReceipt>,
    },
    /// Goods for the ship's own use, aboard her at the port where the lesson says to buy them.
    Stocked {
        actor: ObjId,
        hull: ObjId,
        market: String,
        commodity: String,
        quantity: u64,
    },
    MarketSale {
        sale: TradeReceipt,
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        extra_sales: Vec<TradeReceipt>,
    },
    WorksOrder {
        actor: ObjId,
        market: String,
        recipe: String,
        orders: Vec<WorksReceipt>,
    },
    ShipRefit {
        actor: ObjId,
        hull: ObjId,
        unit: String,
    },
    SurfaceMine {
        receipt: MineReceipt,
    },
    Passenger {
        actor: ObjId,
        npc: ObjId,
        role: String,
        origin: String,
        destination: String,
        /// The player's own passage with the traveler, when that is the proof and not a meeting.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        booking: Option<u64>,
    },
    Contact {
        actor: ObjId,
        npc: ObjId,
        name: String,
    },
    PaidPassage {
        booking: Box<crate::port::passenger::store::Booking>,
        transaction: u64,
        settled_at: i64,
    },
    Survey {
        receipt: SurveyReceipt,
    },
    SurveyCommission {
        commission: Box<SurveyRecord>,
        transaction: u64,
        settled_at: i64,
    },
    ProspectingLicense {
        actor: ObjId,
    },
    RigAboard {
        actor: ObjId,
        hull: ObjId,
        rig: ObjId,
        mark: String,
    },
}
impl ObjectiveProof {
    pub fn check(&self, objective: &Objective) -> Result<(), String> {
        let valid = match (self, objective) {
            (Self::CoopEnrolment { actor, hull, .. }, Objective::CoopEnrolment) => {
                actor.0 != 0 && hull.0 != 0
            }
            (
                Self::Trade {
                    purchase,
                    extra_purchases,
                    sale,
                    extra_sales,
                },
                Objective::Trade {
                    origin,
                    destination,
                    commodity,
                    quantity,
                },
            ) => {
                let bought = [std::slice::from_ref(purchase), extra_purchases].concat();
                let sold = [std::slice::from_ref(sale), extra_sales].concat();
                check_cumulative_market_receipts(
                    purchase,
                    extra_purchases,
                    true,
                    origin,
                    commodity,
                    *quantity,
                )? && check_cumulative_market_receipts(
                    sale,
                    extra_sales,
                    false,
                    destination,
                    commodity,
                    *quantity,
                )? && purchase.actor == sale.actor
                    && bought
                        .iter()
                        .chain(&sold)
                        .all(|lot| lot.hold == purchase.hold)
                    && !bought.iter().any(|lot| sold.iter().any(|s| s.same_as(lot)))
                    && delivered(&bought, &sold, destination, *quantity).is_some()
            }
            (
                Self::MarketPurchase {
                    purchase,
                    extra_purchases,
                },
                Objective::MarketPurchase {
                    market,
                    commodity,
                    quantity,
                },
            ) => check_cumulative_market_receipts(
                purchase,
                extra_purchases,
                true,
                market,
                commodity,
                *quantity,
            )?,
            (
                Self::Stocked {
                    actor,
                    hull,
                    market,
                    commodity,
                    quantity,
                },
                Objective::MarketPurchase {
                    market: at,
                    commodity: good,
                    quantity: least,
                },
            ) => {
                actor.0 != 0
                    && hull.0 != 0
                    && market == at
                    && commodity == good
                    && quantity >= least
            }
            (
                Self::MarketSale { sale, extra_sales },
                Objective::MarketSale {
                    market,
                    commodity,
                    quantity,
                },
            ) => check_cumulative_market_receipts(
                sale,
                extra_sales,
                false,
                market,
                commodity,
                *quantity,
            )?,
            (
                Self::WorksOrder {
                    actor,
                    market,
                    recipe,
                    orders,
                },
                Objective::WorksOrder {
                    market: at,
                    recipe: asked,
                    runs,
                },
            ) => actor.0 != 0 && market == at && recipe == asked && works::reach(orders, *runs),
            (Self::ShipRefit { actor, hull, unit }, Objective::ShipRefit { unit: expected }) => {
                actor.0 != 0
                    && hull.0 != 0
                    && unit == expected
                    && unit.len() <= 128
                    && CanonicalId::new(unit).is_ok()
            }
            (
                Self::SurfaceMine { receipt },
                Objective::SurfaceMine {
                    commodity,
                    quantity,
                },
            ) => {
                receipt.check()?;
                receipt.commodity == *commodity && receipt.quantity >= *quantity
            }
            (
                Self::Passenger {
                    actor,
                    npc,
                    role,
                    origin,
                    destination,
                    ..
                },
                Objective::Passenger { npc: expected },
            ) => {
                actor.0 != 0
                    && npc == expected
                    && !role.is_empty()
                    && role.len() <= 160
                    && origin != destination
                    && origin.len() <= 128
                    && destination.len() <= 128
                    && CanonicalId::new(origin).is_ok()
                    && CanonicalId::new(destination).is_ok()
            }
            (
                Self::SurveyCommission {
                    commission,
                    settled_at,
                    ..
                },
                Objective::SurveyCommission,
            ) => {
                commission.check()?;
                commission.cancelled.is_none()
                    && commission
                        .completed
                        .as_ref()
                        .is_some_and(|completed| *settled_at >= completed.at_utc)
            }
            (Self::Survey { receipt }, Objective::Survey { mode }) => {
                receipt.check()?;
                &receipt.mode == mode
            }
            (Self::Contact { actor, npc, name }, Objective::Contact { npc: expected }) => {
                actor.0 != 0
                    && npc.0 != 0
                    && actor != npc
                    && npc == expected
                    && !name.trim().is_empty()
                    && name.len() <= 128
                    && !name.contains('\0')
            }
            (
                Self::PaidPassage {
                    booking,
                    settled_at,
                    ..
                },
                Objective::PaidPassage {
                    npc,
                    origin,
                    destination,
                },
            ) => {
                booking.check()?;
                booking.npc == *npc
                    && booking.origin == *origin
                    && booking.destination == *destination
                    && booking.phase == crate::port::passenger::store::Phase::Delivered
                    && booking
                        .delivered
                        .as_ref()
                        .is_some_and(|delivered| *settled_at >= delivered.at_utc)
            }
            (Self::ProspectingLicense { actor }, Objective::ProspectingLicense) => actor.0 != 0,
            (
                Self::RigAboard {
                    actor,
                    hull,
                    rig,
                    mark,
                },
                Objective::RigAboard,
            ) => {
                actor.0 != 0
                    && hull.0 != 0
                    && rig.0 != 0
                    && !mark.trim().is_empty()
                    && mark.len() <= 64
                    && !mark.contains('\0')
            }
            _ => false,
        };
        valid
            .then_some(())
            .ok_or_else(|| "objective evidence does not match this lesson".into())
    }
    pub fn check_for(
        &self,
        objective: &Objective,
        actor: ObjId,
        accepted: &Stamp,
        checked: &Stamp,
    ) -> Result<(), String> {
        self.check(objective)?;
        let valid = checked.at_utc >= accepted.at_utc
            && checked.at_ic >= accepted.at_ic
            && match self {
                Self::CoopEnrolment { actor: who, .. }
                | Self::ShipRefit { actor: who, .. }
                | Self::Stocked { actor: who, .. }
                | Self::Passenger { actor: who, .. }
                | Self::Contact { actor: who, .. }
                | Self::ProspectingLicense { actor: who }
                | Self::RigAboard { actor: who, .. } => *who == actor,
                Self::Trade {
                    purchase,
                    extra_purchases,
                    sale,
                    extra_sales,
                } => {
                    purchase.actor == actor
                        && std::iter::once(purchase)
                            .chain(extra_purchases)
                            .all(|lot| lot.accepted_at >= accepted.at_utc)
                        && std::iter::once(sale)
                            .chain(extra_sales)
                            .all(|lot| lot.settled_at <= checked.at_utc)
                }
                Self::MarketPurchase {
                    purchase,
                    extra_purchases,
                } => std::iter::once(purchase)
                    .chain(extra_purchases.iter())
                    .all(|r| {
                        r.actor == actor
                            && r.accepted_at >= accepted.at_utc
                            && r.settled_at <= checked.at_utc
                    }),
                Self::MarketSale { sale, extra_sales } => {
                    std::iter::once(sale).chain(extra_sales.iter()).all(|r| {
                        r.actor == actor
                            && r.accepted_at >= accepted.at_utc
                            && r.settled_at <= checked.at_utc
                    })
                }
                Self::WorksOrder {
                    actor: who, orders, ..
                } => *who == actor && works::between(orders, accepted, checked),
                Self::SurfaceMine { receipt } => receipt.between(actor, accepted, checked),
                Self::SurveyCommission {
                    commission,
                    settled_at,
                    ..
                } => {
                    commission.pilot == actor
                        && commission.completed.as_ref().is_some_and(|completed| {
                            completed.at_ic > accepted.at_ic
                                && completed.at_ic <= checked.at_ic
                                && completed.at_utc >= accepted.at_utc
                                && completed.at_utc <= checked.at_utc
                        })
                        && *settled_at <= checked.at_utc
                }
                Self::Survey { receipt } => {
                    receipt.actor == actor
                        && receipt.started_ic > accepted.at_ic
                        && receipt.due_ic <= checked.at_ic
                        && receipt.at_utc >= accepted.at_utc
                        && receipt.at_utc <= checked.at_utc
                }
                Self::PaidPassage {
                    booking,
                    settled_at,
                    ..
                } => {
                    booking.captain == actor
                        && booking.delivered.as_ref().is_some_and(|delivered| {
                            delivered.at_ic > accepted.at_ic
                                && delivered.at_ic <= checked.at_ic
                                && delivered.at_utc >= accepted.at_utc
                                && delivered.at_utc <= checked.at_utc
                        })
                        && *settled_at <= checked.at_utc
                }
            };
        valid
            .then_some(())
            .ok_or_else(|| "objective evidence belongs to another actor or time".into())
    }
}

pub fn register_survey_family(
    reg: &mut Registrar<'_>,
) -> Result<StateFamilyHandle<ObjId, SurveyEvidenceBook>, ModError> {
    reg.state(TradeEvidenceStore::default());
    reg.state_family(
        crate::port::families::family_descriptor(
            SURVEY_FAMILY,
            "tacsim.quest_survey_actor.v1",
            SURVEY_FAMILY,
        )?
        .with_limits(32, 4096)
        .map_err(|e| ModError::msg(e.to_string()))?,
        |actor: &ObjId| {
            if actor.0 != 0 {
                Ok(actor.0.to_string())
            } else {
                Err("invalid survey actor".into())
            }
        },
        |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
        SurveyEvidenceBook::check,
        |book: &SurveyEvidenceBook| serde_json::to_value(book).map_err(|e| e.to_string()),
    )
}

pub(crate) fn log_survey(
    txn: &mut ActionTxn<'_>,
    family: &StateFamilyHandle<ObjId, SurveyEvidenceBook>,
    act: &Act,
    tv: ObjId,
    at_utc: i64,
) -> Result<(), ActionError> {
    let mode = match act.kind {
        ActKind::Scan => "scan",
        ActKind::Sound => "sound",
        _ => return Ok(()),
    };
    let error = || {
        crate::port_tick::port_error(
            ActionErrorCode::Integrity,
            "quest survey evidence is unreadable",
        )
    };
    let existing = txn
        .get(family, &act.operator)
        .map_err(|_| error())?
        .cloned();
    let mut book = existing.clone().unwrap_or(SurveyEvidenceBook {
        schema: 1,
        actor: act.operator,
        scan: None,
        sound: None,
        mined: Vec::new(),
    });
    book.check().map_err(|_| error())?;
    if book.actor != act.operator {
        return Err(error());
    }
    let receipt = SurveyReceipt {
        actor: act.operator,
        tv,
        ordinal: act.ordinal,
        site: act.site.clone(),
        mode: mode.into(),
        started_ic: act.started_ic,
        due_ic: act.due_ic,
        at_utc,
    };
    let slot = if mode == "scan" {
        &mut book.scan
    } else {
        &mut book.sound
    };
    // A late old finish cannot replace a more recently started, completed act.
    if slot.as_ref().is_none_or(|old| {
        (old.started_ic, old.due_ic, old.at_utc)
            <= (receipt.started_ic, receipt.due_ic, receipt.at_utc)
    }) {
        *slot = Some(receipt);
    }
    book.check().map_err(|_| error())?;
    if existing.is_some() {
        txn.replace(family, &act.operator, book)
    } else {
        txn.insert(family, &act.operator, book)
    }
    .map_err(|_| error())?;
    Ok(())
}

#[allow(clippy::too_many_arguments)]
pub(crate) fn log_mine(
    txn: &mut ActionTxn<'_>,
    family: &StateFamilyHandle<ObjId, SurveyEvidenceBook>,
    actor: ObjId,
    tv: ObjId,
    ordinal: u32,
    site: &CanonicalId,
    commodity: &CanonicalId,
    quantity: u64,
    due_ic: i64,
    at_utc: i64,
) -> Result<(), ActionError> {
    if quantity == 0 {
        return Ok(());
    }
    let error = || {
        crate::port_tick::port_error(
            ActionErrorCode::Integrity,
            "quest mining evidence is unreadable",
        )
    };
    let existing = txn.get(family, &actor).map_err(|_| error())?.cloned();
    let mut book = existing.clone().unwrap_or(SurveyEvidenceBook {
        schema: 1,
        actor,
        scan: None,
        sound: None,
        mined: Vec::new(),
    });
    book.check().map_err(|_| error())?;
    if book.actor != actor {
        return Err(error());
    }
    let receipt = MineReceipt {
        actor,
        tv,
        ordinal,
        site: site.clone(),
        commodity: commodity.as_str().into(),
        quantity,
        due_ic,
        at_utc,
    };
    receipt.check().map_err(|_| error())?;
    if let Some(slot) = book
        .mined
        .iter_mut()
        .find(|old| old.commodity == receipt.commodity)
    {
        if (slot.due_ic, slot.at_utc) <= (receipt.due_ic, receipt.at_utc) {
            *slot = receipt;
        }
    } else {
        if book.mined.len() >= 16
            && let Some((oldest, _)) = book
                .mined
                .iter()
                .enumerate()
                .min_by_key(|(_, r)| (r.due_ic, r.at_utc))
        {
            book.mined.remove(oldest);
        }
        book.mined.push(receipt);
        book.mined.sort_by(|a, b| a.commodity.cmp(&b.commodity));
    }
    book.check().map_err(|_| error())?;
    if existing.is_some() {
        txn.replace(family, &actor, book)
    } else {
        txn.insert(family, &actor, book)
    }
    .map_err(|_| error())?;
    Ok(())
}

/// Used by the quest provider's real typed read at offer, guard and prepare.
pub fn proof_current(
    book: Option<&SurveyEvidenceBook>,
    actor: ObjId,
    proof: &ObjectiveProof,
) -> bool {
    match proof {
        ObjectiveProof::Survey { receipt } => book.is_some_and(|book| {
            book.check().is_ok() && book.actor == actor && book.get(&receipt.mode) == Some(receipt)
        }),
        ObjectiveProof::SurfaceMine { receipt } => book.is_some_and(|book| {
            book.check().is_ok()
                && book.actor == actor
                && book.mined(&receipt.commodity) == Some(receipt)
        }),
        _ => true,
    }
}

fn check_cumulative_market_receipts(
    primary: &TradeReceipt,
    extras: &[TradeReceipt],
    expected_purchase: bool,
    market: &str,
    commodity: &str,
    quantity: u64,
) -> Result<bool, String> {
    if extras.len() >= MAX_CUMULATIVE_RECEIPTS {
        return Ok(false);
    }
    let mut quotes = BTreeSet::new();
    let mut contracts = BTreeSet::new();
    let mut transactions = BTreeSet::new();
    let mut total = 0u64;
    for r in std::iter::once(primary).chain(extras.iter()) {
        r.check()?;
        if r.purchase != expected_purchase
            || r.actor != primary.actor
            || r.market != market
            || r.commodity != commodity
            || !quotes.insert(r.quote)
            || !contracts.insert(r.contract)
            || !transactions.insert(r.transaction)
        {
            return Ok(false);
        }
        total = total.saturating_add(r.quantity);
    }
    Ok(total >= quantity)
}

/// The lots of one hold that a trade counts, up to the one that finishes it.
pub(super) struct Haul {
    bought: Vec<TradeReceipt>,
    sold: Vec<TradeReceipt>,
    /// What was bought and not sold again.
    pub aboard: u64,
    /// What was sold at the destination.
    pub delivered: u64,
}

/// **What finishes a trade of one hold**: the purchases, and the sales at `destination` that took
/// `quantity` of what those purchases had brought aboard by then. Each unit counts once, so a sale never
/// counts for more than was bought and paid before it. A sale anywhere else, as back at the origin, takes
/// away from what is aboard and delivers nothing. `None` while the sales do not reach `quantity`.
fn delivered(
    purchases: &[TradeReceipt],
    sales: &[TradeReceipt],
    destination: &str,
    quantity: u64,
) -> Option<(Vec<TradeReceipt>, Vec<TradeReceipt>)> {
    let haul = haul(purchases, sales, destination, quantity);
    (haul.delivered >= quantity).then_some((haul.bought, haul.sold))
}

/// How far the lots of one hold bring a trade, by the rule of [`delivered`].
pub(super) fn haul(
    purchases: &[TradeReceipt],
    sales: &[TradeReceipt],
    destination: &str,
    quantity: u64,
) -> Haul {
    let mut lots: Vec<&TradeReceipt> = purchases.iter().chain(sales).collect();
    // A purchase counts from its payment and a sale from its agreement, the purchase first.
    lots.sort_by_key(|lot| {
        if lot.purchase {
            (lot.settled_at, 0, lot.quote)
        } else {
            (lot.accepted_at, 1, lot.quote)
        }
    });
    let mut haul = Haul {
        bought: Vec::new(),
        sold: Vec::new(),
        aboard: 0,
        delivered: 0,
    };
    for lot in lots {
        if lot.purchase {
            haul.aboard = haul.aboard.saturating_add(lot.quantity);
            haul.bought.push(lot.clone());
            continue;
        }
        let taken = lot.quantity.min(haul.aboard);
        haul.aboard -= taken;
        if taken > 0 && lot.market == destination {
            haul.delivered = haul.delivered.saturating_add(taken);
            haul.sold.push(lot.clone());
            if haul.delivered >= quantity {
                break;
            }
        }
    }
    haul
}

/// Keeps `lot` among `lots`, once. Of more lots than a record holds, the smallest gives way.
fn keep_lot(lots: &mut Vec<TradeReceipt>, lot: TradeReceipt) -> bool {
    if lots.iter().any(|old| old.same_as(&lot)) {
        return false;
    }
    if lots.len() >= MAX_CUMULATIVE_RECEIPTS {
        let size = |r: &TradeReceipt| (r.quantity, r.accepted_at, r.settled_at, r.quote);
        let smallest = lots.iter().enumerate().min_by_key(|(_, old)| size(old));
        let Some(at) = smallest.and_then(|(at, old)| (size(old) < size(&lot)).then_some(at)) else {
            return false;
        };
        lots.remove(at);
    }
    lots.push(lot);
    lots.sort_by_key(|r| (r.accepted_at, r.settled_at, r.quote, r.contract));
    true
}

fn is_market_objective(objective: &Objective) -> bool {
    matches!(
        objective,
        Objective::Trade { .. } | Objective::MarketPurchase { .. } | Objective::MarketSale { .. }
    )
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct TradeWatch {
    key: QuestKey,
    checkpoint: String,
    accepted: Stamp,
    objective: Objective,
    /// The lots that add up to a purchase or a sale. Of a trade, the purchases of every hold: they are
    /// no acknowledged progress until sales of the same hold finish it.
    #[serde(default)]
    candidates: Vec<TradeReceipt>,
    /// The sales at both ends of a trade that is not finished.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    sales: Vec<TradeReceipt>,
    purchase: Option<TradeReceipt>,
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    extra_purchases: Vec<TradeReceipt>,
    sale: Option<TradeReceipt>,
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    extra_sales: Vec<TradeReceipt>,
}
impl TradeWatch {
    fn is_satisfied(&self) -> bool {
        match &self.objective {
            Objective::Trade { .. } => self.purchase.is_some() && self.sale.is_some(),
            Objective::MarketPurchase { quantity, .. } => {
                self.purchase.is_some()
                    || self
                        .candidates
                        .iter()
                        .map(|r| r.quantity)
                        .fold(0u64, u64::saturating_add)
                        >= *quantity
            }
            Objective::MarketSale { quantity, .. } => {
                self.sale.is_some()
                    || self
                        .candidates
                        .iter()
                        .map(|r| r.quantity)
                        .fold(0u64, u64::saturating_add)
                        >= *quantity
            }
            _ => false,
        }
    }
    fn matches_market_lot(&self, receipt: &TradeReceipt) -> bool {
        if receipt.accepted_at < self.accepted.at_utc {
            return false;
        }
        match &self.objective {
            Objective::MarketPurchase {
                market, commodity, ..
            } => receipt.purchase && receipt.market == *market && receipt.commodity == *commodity,
            Objective::MarketSale {
                market, commodity, ..
            } => !receipt.purchase && receipt.market == *market && receipt.commodity == *commodity,
            _ => false,
        }
    }
    fn remember_market_lot(&mut self, receipt: TradeReceipt) -> bool {
        if !self.matches_market_lot(&receipt) {
            return false;
        }
        match &self.objective {
            Objective::MarketPurchase { quantity, .. } if receipt.quantity >= *quantity => {
                if self.purchase.as_ref() == Some(&receipt) {
                    return false;
                }
                self.purchase = Some(receipt);
                self.candidates.clear();
                return true;
            }
            Objective::MarketSale { quantity, .. } if receipt.quantity >= *quantity => {
                if self.sale.as_ref() == Some(&receipt) {
                    return false;
                }
                self.sale = Some(receipt);
                self.candidates.clear();
                return true;
            }
            Objective::MarketPurchase { .. } if self.purchase.is_some() => return false,
            Objective::MarketSale { .. } if self.sale.is_some() => return false,
            _ => {}
        }
        keep_lot(&mut self.candidates, receipt)
    }
    /// A purchase at the trade's origin, or a sale at either end.
    fn matches_trade_lot(&self, receipt: &TradeReceipt) -> bool {
        let Objective::Trade {
            origin,
            destination,
            commodity,
            ..
        } = &self.objective
        else {
            return false;
        };
        receipt.commodity == *commodity
            && receipt.accepted_at >= self.accepted.at_utc
            && (receipt.market == *origin || !receipt.purchase && receipt.market == *destination)
    }
    fn remember_trade_lot(&mut self, receipt: TradeReceipt) -> bool {
        if self.is_satisfied() || !self.matches_trade_lot(&receipt) {
            return false;
        }
        let lots = if receipt.purchase {
            &mut self.candidates
        } else {
            &mut self.sales
        };
        keep_lot(lots, receipt)
    }
    /// Finishes the trade with the lots of one hold that do it, of those that are `paid`.
    fn finish_trade(&mut self, paid: impl Fn(&TradeReceipt) -> bool) -> bool {
        let Objective::Trade {
            destination,
            quantity,
            ..
        } = &self.objective
        else {
            return false;
        };
        if self.sales.is_empty() || self.is_satisfied() {
            return false;
        }
        let holds: BTreeSet<u64> = self.candidates.iter().map(|lot| lot.hold).collect();
        let Some((mut bought, mut sold)) = holds.into_iter().find_map(|hold| {
            let of_hold = |lots: &[TradeReceipt]| -> Vec<TradeReceipt> {
                let lots = lots.iter().filter(|lot| lot.hold == hold && paid(lot));
                lots.cloned().collect()
            };
            delivered(
                &of_hold(&self.candidates),
                &of_hold(&self.sales),
                destination,
                *quantity,
            )
        }) else {
            return false;
        };
        self.purchase = Some(bought.remove(0));
        self.extra_purchases = bought;
        self.sale = Some(sold.remove(0));
        self.extra_sales = sold;
        self.candidates.clear();
        self.sales.clear();
        true
    }
    /// Whether one hold has all that the trade asks for, of the lots that `count`.
    fn bought_enough(&self, count: impl Fn(&TradeReceipt) -> bool) -> bool {
        let Objective::Trade {
            destination,
            quantity,
            ..
        } = &self.objective
        else {
            return false;
        };
        let holds: BTreeSet<u64> = self.candidates.iter().map(|lot| lot.hold).collect();
        holds.into_iter().any(|hold| {
            let of_hold = |lots: &[TradeReceipt]| -> Vec<TradeReceipt> {
                let lots = lots.iter().filter(|lot| lot.hold == hold && count(lot));
                lots.cloned().collect()
            };
            let (bought, sold) = (of_hold(&self.candidates), of_hold(&self.sales));
            let haul = haul(&bought, &sold, destination, *quantity);
            haul.aboard.saturating_add(haul.delivered) >= *quantity
        })
    }
    /// Every receipt that the watch holds.
    fn receipts(&self) -> impl Iterator<Item = &TradeReceipt> {
        self.purchase
            .iter()
            .chain(&self.extra_purchases)
            .chain(&self.sale)
            .chain(&self.extra_sales)
            .chain(&self.candidates)
            .chain(&self.sales)
    }
    /// Puts the receipts of a trade that is not finished back among its lots. An old record keeps a
    /// lone purchase in the place of a finished one.
    fn reopen(&mut self) -> bool {
        if !matches!(self.objective, Objective::Trade { .. }) {
            return false;
        }
        let mut lots = std::mem::take(&mut self.extra_purchases);
        lots.extend(self.purchase.take());
        lots.extend(self.sale.take());
        lots.append(&mut self.extra_sales);
        let changed = !lots.is_empty();
        for lot in lots {
            self.remember_trade_lot(lot);
        }
        changed
    }
    /// Drops the receipts of payments that were taken back.
    fn drop_reversed(&mut self, reversed: &BTreeSet<u64>) -> bool {
        let stands = |receipt: &TradeReceipt| !reversed.contains(&receipt.transaction);
        if self.receipts().all(stands) {
            return false;
        }
        for one in [&mut self.purchase, &mut self.sale] {
            if one.as_ref().is_some_and(|receipt| !stands(receipt)) {
                *one = None;
            }
        }
        for lots in [
            &mut self.extra_purchases,
            &mut self.extra_sales,
            &mut self.candidates,
            &mut self.sales,
        ] {
            lots.retain(stands);
        }
        self.reopen();
        true
    }
}
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct TradeBook {
    schema: u16,
    actor: ObjId,
    watches: Vec<TradeWatch>,
}
impl TradeBook {
    fn check(&self) -> Result<(), String> {
        if self.schema != 1
            || self.actor.0 == 0
            || self.watches.len() > MAX_WATCHES
            || serde_json::to_vec(self).map_err(|e| e.to_string())?.len() > MAX_TRADE_BYTES
        {
            return Err("invalid quest trade evidence book".into());
        }
        let mut seen = BTreeSet::new();
        for watch in &self.watches {
            watch.key.check()?;
            watch.objective.check()?;
            let trade = matches!(watch.objective, Objective::Trade { .. });
            let trade_lots = [&watch.sales, &watch.extra_purchases, &watch.extra_sales];
            if !is_market_objective(&watch.objective)
                || watch.candidates.len() > MAX_CUMULATIVE_RECEIPTS
                || watch.sales.len() > MAX_CUMULATIVE_RECEIPTS
                || (!trade && trade_lots.iter().any(|lots| !lots.is_empty()))
                || watch.checkpoint.len() > 64
                || CanonicalId::new(&watch.checkpoint).is_err()
                || !seen.insert((watch.key.clone(), watch.checkpoint.clone()))
            {
                return Err("invalid quest trade watch".into());
            }
            match &watch.objective {
                Objective::Trade { .. } => {
                    let mut contracts = BTreeSet::new();
                    for (lots, purchase) in [(&watch.candidates, true), (&watch.sales, false)] {
                        for lot in lots {
                            lot.check()?;
                            if lot.actor != self.actor
                                || lot.purchase != purchase
                                || !watch.matches_trade_lot(lot)
                                || !contracts.insert(lot.contract)
                                || watch.sale.is_some()
                            {
                                return Err("invalid unmatched quest trade".into());
                            }
                        }
                    }
                    if let Some(purchase) = &watch.purchase {
                        purchase.check()?;
                        if purchase.actor != self.actor
                            || !purchase.purchase
                            || purchase.accepted_at < watch.accepted.at_utc
                        {
                            return Err("invalid quest purchase".into());
                        }
                    }
                    if let Some(sale) = &watch.sale {
                        ObjectiveProof::Trade {
                            purchase: watch.purchase.clone().ok_or("sale without purchase")?,
                            extra_purchases: watch.extra_purchases.clone(),
                            sale: sale.clone(),
                            extra_sales: watch.extra_sales.clone(),
                        }
                        .check(&watch.objective)?;
                    } else if !watch.extra_purchases.is_empty() || !watch.extra_sales.is_empty() {
                        return Err("lots without a finished quest trade".into());
                    }
                }
                Objective::MarketPurchase { .. } => {
                    if watch.sale.is_some()
                        || (watch.purchase.is_some() && !watch.candidates.is_empty())
                    {
                        return Err("invalid market purchase watch".into());
                    }
                    let mut contracts = BTreeSet::new();
                    for candidate in &watch.candidates {
                        candidate.check()?;
                        if candidate.actor != self.actor
                            || !watch.matches_market_lot(candidate)
                            || !contracts.insert(candidate.contract)
                        {
                            return Err("invalid market purchase lot".into());
                        }
                    }
                    if let Some(purchase) = &watch.purchase {
                        purchase.check()?;
                        if purchase.actor != self.actor
                            || purchase.accepted_at < watch.accepted.at_utc
                        {
                            return Err("invalid quest purchase".into());
                        }
                        ObjectiveProof::MarketPurchase {
                            purchase: purchase.clone(),
                            extra_purchases: Vec::new(),
                        }
                        .check(&watch.objective)?;
                    }
                }
                Objective::MarketSale { .. } => {
                    if watch.purchase.is_some()
                        || (watch.sale.is_some() && !watch.candidates.is_empty())
                    {
                        return Err("invalid market sale watch".into());
                    }
                    let mut contracts = BTreeSet::new();
                    for candidate in &watch.candidates {
                        candidate.check()?;
                        if candidate.actor != self.actor
                            || !watch.matches_market_lot(candidate)
                            || !contracts.insert(candidate.contract)
                        {
                            return Err("invalid market sale lot".into());
                        }
                    }
                    if let Some(sale) = &watch.sale {
                        sale.check()?;
                        if sale.actor != self.actor || sale.accepted_at < watch.accepted.at_utc {
                            return Err("invalid quest sale".into());
                        }
                        ObjectiveProof::MarketSale {
                            sale: sale.clone(),
                            extra_sales: Vec::new(),
                        }
                        .check(&watch.objective)?;
                    }
                }
                _ => return Err("invalid quest trade watch".into()),
            }
        }
        Ok(())
    }
    /// The saved book of `actor`. `None` when it cannot be read.
    fn read(value: &Value, actor: ObjId) -> Option<Self> {
        let mut book: Self = serde_json::from_value(value.clone()).ok()?;
        if book.actor != actor || book.check().is_err() {
            return None;
        }
        book.share_receipts();
        Some(book)
    }
    /// **Gives each open trade the receipts of this pilot that another watch kept.** A trade of an
    /// older record refused every lot smaller than itself, and the market may have forgotten it.
    fn share_receipts(&mut self) {
        let kept = self.watches.iter().flat_map(TradeWatch::receipts);
        let kept: Vec<TradeReceipt> = kept.cloned().collect();
        for watch in &mut self.watches {
            for receipt in &kept {
                watch.remember_trade_lot(receipt.clone());
            }
        }
    }
}

/// Owner documents, not a UI projection. Unreadable keys remain claimed.
#[derive(Clone, Default)]
pub(crate) struct TradeEvidenceStore {
    books: BTreeMap<ObjId, TradeBook>,
    unreadable: BTreeSet<ObjId>,
    /// High-water settled `QuoteId` already inspected by `reconcile` (`P2-TSW-42`).
    last_reconciled_quote: u64,
    /// Actors whose `TradeBook` recently gained a committed watch and need one backfill scan.
    needs_backfill: BTreeSet<ObjId>,
}

pub(crate) fn boot(ctx: &mut ModuleCtx<'_>, data: &ModuleBootData) -> Result<(), ModError> {
    let mut loaded = TradeEvidenceStore::default();
    for (key, value) in &data.kv {
        let Some(id) = key.strip_prefix(TRADE_PREFIX) else {
            continue;
        };
        let Ok(raw) = id.parse::<u32>() else { continue };
        let actor = ObjId(raw);
        if raw == 0 || raw.to_string() != id {
            continue;
        }
        if let Some(book) = TradeBook::read(value, actor) {
            if !book.watches.is_empty() {
                if book.watches.iter().any(|w| !w.is_satisfied()) {
                    loaded.needs_backfill.insert(actor);
                }
                loaded.books.insert(actor, book);
            }
        } else {
            loaded.unreadable.insert(actor);
            tracing::warn!(
                actor = actor.0,
                "quest trade evidence is unreadable; progress fails closed"
            );
        }
    }
    *ctx.w
        .module_state_mut::<TradeEvidenceStore>()
        .ok_or_else(|| ModError::msg("quest trade evidence store missing"))? = loaded;
    Ok(())
}
fn emit_book_write(out: &mut mush_core::Outbox, book: &TradeBook) -> Result<(), String> {
    book.check()?;
    let value = serde_json::to_value(book).map_err(|e| e.to_string())?;
    crate::store::push_op(
        out,
        ModuleWrite::JsonSet {
            key: SmolStr::new(format!("{TRADE_PREFIX}{}", book.actor.0)),
            value,
        },
    );
    Ok(())
}
fn emit_book_delete(out: &mut mush_core::Outbox, actor: ObjId) {
    crate::store::push_op(
        out,
        ModuleWrite::Del {
            key: SmolStr::new(format!("{TRADE_PREFIX}{}", actor.0)),
        },
    );
}
fn put_book(ctx: &mut Ctx<'_>, book: TradeBook) -> Result<(), String> {
    let actor = book.actor;
    if book.watches.is_empty() {
        let store = ctx
            .w
            .module_state_mut::<TradeEvidenceStore>()
            .ok_or("quest evidence unavailable")?;
        if store.unreadable.contains(&actor) {
            return Err("quest evidence needs staff repair".into());
        }
        store.books.remove(&actor);
        store.needs_backfill.remove(&actor);
        emit_book_delete(ctx.out, actor);
        return Ok(());
    }
    book.check()?;
    let value = serde_json::to_value(&book).map_err(|e| e.to_string())?;
    let store = ctx
        .w
        .module_state_mut::<TradeEvidenceStore>()
        .ok_or("quest evidence unavailable")?;
    if store.unreadable.contains(&actor) {
        return Err("quest evidence needs staff repair".into());
    }
    if !store.books.contains_key(&actor) && store.books.len() >= MAX_TRADE_BOOKS {
        return Err("quest trade evidence store is full".into());
    }
    store.books.insert(actor, book);
    crate::store::push_op(
        ctx.out,
        ModuleWrite::JsonSet {
            key: SmolStr::new(format!("{TRADE_PREFIX}{}", actor.0)),
            value,
        },
    );
    Ok(())
}

/// Ensures committed active Trade quests have a watch in `TradeEvidenceStore` (`P2-TSW-42`).
/// Never called before acceptance commits; short-circuits immediately for non-Trade quests.
pub(crate) fn watch(ctx: &mut Ctx<'_>, row: &QuestRecord) -> Result<(), String> {
    if !row.is_active()
        || !row
            .definition
            .checkpoints
            .iter()
            .any(|c| is_market_objective(&c.objective))
    {
        return Ok(());
    }
    row.check()?;
    let store = ctx
        .w
        .module_state_mut::<TradeEvidenceStore>()
        .ok_or("quest evidence unavailable")?;
    if store.unreadable.contains(&row.actor) {
        return Err("quest evidence needs staff repair".into());
    }
    if store.books.get(&row.actor).is_some_and(|book| {
        row.definition
            .checkpoints
            .iter()
            .filter(|c| is_market_objective(&c.objective))
            .all(|cp| {
                book.watches.iter().any(|w| {
                    w.key == row.key
                        && w.checkpoint == cp.id
                        && w.accepted == row.accepted
                        && w.objective == cp.objective
                })
            })
    }) {
        return Ok(());
    }
    let already_present = store.books.contains_key(&row.actor);
    if !already_present && store.books.len() >= MAX_TRADE_BOOKS {
        return Err("quest trade evidence store is full".into());
    }
    let mut book = store.books.get(&row.actor).cloned().unwrap_or(TradeBook {
        schema: 1,
        actor: row.actor,
        watches: Vec::new(),
    });
    let mut changed = false;
    for checkpoint in &row.definition.checkpoints {
        if !is_market_objective(&checkpoint.objective) {
            continue;
        }
        let fresh = TradeWatch {
            key: row.key.clone(),
            checkpoint: checkpoint.id.clone(),
            accepted: row.accepted.clone(),
            objective: checkpoint.objective.clone(),
            candidates: Vec::new(),
            sales: Vec::new(),
            purchase: None,
            extra_purchases: Vec::new(),
            sale: None,
            extra_sales: Vec::new(),
        };
        if let Some(existing) = book
            .watches
            .iter_mut()
            .find(|w| w.key == row.key && w.checkpoint == checkpoint.id)
        {
            if existing.accepted != fresh.accepted || existing.objective != fresh.objective {
                *existing = fresh;
                changed = true;
            }
        } else {
            if book.watches.len() >= MAX_WATCHES {
                return Err("quest trade evidence is full".into());
            }
            book.watches.push(fresh);
            changed = true;
        }
    }
    if changed {
        store.needs_backfill.insert(row.actor);
        put_book(ctx, book)?;
    }
    Ok(())
}

/// Outcome of pruning one actor's `TradeBook` (`P2-TSW-42`).
enum PruneAction {
    Update(ObjId),
    Delete(ObjId),
}

impl TradeEvidenceStore {
    fn prune_in_place(
        &mut self,
        rows: &[QuestRecord],
        refreshed_actors: &BTreeSet<ObjId>,
    ) -> Vec<PruneAction> {
        let mut active_trade_keys: BTreeMap<ObjId, BTreeSet<QuestKey>> = BTreeMap::new();
        let mut inactive_keys: BTreeMap<ObjId, BTreeSet<QuestKey>> = BTreeMap::new();
        for row in rows {
            if row.is_active() {
                if row
                    .definition
                    .checkpoints
                    .iter()
                    .any(|c| is_market_objective(&c.objective))
                {
                    active_trade_keys
                        .entry(row.actor)
                        .or_default()
                        .insert(row.key.clone());
                }
            } else {
                inactive_keys
                    .entry(row.actor)
                    .or_default()
                    .insert(row.key.clone());
            }
        }
        let actors: Vec<ObjId> = self
            .books
            .keys()
            .copied()
            .filter(|actor| refreshed_actors.contains(actor) || inactive_keys.contains_key(actor))
            .collect();
        let mut actions = Vec::new();
        for actor in actors {
            if self.unreadable.contains(&actor) {
                continue;
            }
            let Some(book) = self.books.get_mut(&actor) else {
                continue;
            };
            let before_len = book.watches.len();
            if refreshed_actors.contains(&actor) {
                let active = active_trade_keys.get(&actor);
                book.watches
                    .retain(|watch| active.is_some_and(|keys| keys.contains(&watch.key)));
            } else if let Some(inactive) = inactive_keys.get(&actor) {
                book.watches.retain(|watch| !inactive.contains(&watch.key));
            }
            if book.watches.len() == before_len {
                continue;
            }
            if book.watches.is_empty() {
                self.books.remove(&actor);
                self.needs_backfill.remove(&actor);
                actions.push(PruneAction::Delete(actor));
            } else {
                actions.push(PruneAction::Update(actor));
            }
        }
        actions
    }
}

/// Prunes trade watches for completed, abandoned, declined, or absent quests and deletes
/// empty `TradeBook` KV documents (`P2-TSW-42`).
pub(crate) fn prune_for_rows(
    ctx: &mut Ctx<'_>,
    rows: &[QuestRecord],
    refreshed_actors: &BTreeSet<ObjId>,
) {
    let Some(store) = ctx.w.module_state_mut::<TradeEvidenceStore>() else {
        return;
    };
    let actions = store.prune_in_place(rows, refreshed_actors);
    for action in actions {
        match action {
            PruneAction::Delete(actor) => emit_book_delete(ctx.out, actor),
            PruneAction::Update(actor) => {
                if let Some(book) = store.books.get(&actor)
                    && let Err(error) = emit_book_write(ctx.out, book)
                {
                    tracing::warn!(%error, actor = actor.0, "quest pruned trade book could not be written");
                }
            }
        }
    }
}

fn paid_transaction(w: &World, contract: u64, transaction: u64, at: i64) -> bool {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let transaction = TransactionId(transaction);
    let key = mush_economy::settle_key(ContractId(contract));
    let receipt = economy
        .snapshot()
        .idempotency(&key)
        .or_else(|| economy.cold_key(&key).and_then(|cold| cold.record.as_ref()));
    !economy.is_frozen()
        && !economy.snapshot().is_reversed(transaction)
        && receipt.is_some_and(|receipt| {
            receipt.idempotency == key
                && receipt.transaction == transaction
                && receipt.posted_at == at
        })
        && economy
            .snapshot()
            .contract(ContractId(contract))
            // Economy may prune an old terminal contract. Its exact settlement
            // key still resolves through the journal-backed cold receipt store.
            .is_none_or(|c| {
                c.pending.is_none() && c.state == ContractState::Settled { transaction }
            })
}
fn paid(w: &World, receipt: &TradeReceipt) -> bool {
    paid_transaction(w, receipt.contract, receipt.transaction, receipt.settled_at)
}
/// **Whether `vault` lies ashore**, as a locker does, and is no ship's hold ([`hold_vault`]). One that
/// is gone was a hold: a locker never closes.
pub(super) fn is_ashore(w: &World, vault: u64) -> bool {
    w.module_state::<EconomyStore>()
        .and_then(|economy| economy.snapshot().vault(VaultId(vault)))
        .is_some_and(|vault| !matches!(vault.backing, CustodyRef::SpatialInterior(_)))
}
/// Whether a trade counts `receipt`: what it buys goes into the hold of a ship. A book keeps a purchase
/// that went ashore too, so that its player hears of it once.
fn counts_for_trade(w: &World, receipt: &TradeReceipt) -> bool {
    !receipt.purchase || !is_ashore(w, receipt.hold)
}
/// The player of a trade that a quest can count. The other side is an organization, as every house of a
/// port is. A person never counts.
fn quote_actor(q: &Quote) -> Option<ObjId> {
    let lot = q.lot.as_ref()?;
    match (&q.buyer, &q.seller, lot.kind) {
        (
            PrincipalId::Object(actor),
            PrincipalId::Organization(_),
            PaidKind::Draw | PaidKind::Hold,
        ) => Some(*actor),
        (PrincipalId::Organization(_), PrincipalId::Object(actor), PaidKind::Deliver) => {
            Some(*actor)
        }
        _ => None,
    }
}
/// The deals of `actor` that are in force and that no receipt counts yet ([`from_quote`]): their
/// purchases (`Draw`) or their sales (`Deliver`).
pub(super) fn agreed_lots(
    w: &World,
    actor: ObjId,
    kind: PaidKind,
) -> impl Iterator<Item = (&Quote, &PaidLot)> {
    own_quotes(w, actor, kind)
        .into_iter()
        .filter_map(move |quote| {
            let lot = quote.lot.as_ref()?;
            let economy = w.module_state::<EconomyStore>()?.snapshot();
            let in_force = match economy.contract(quote.contract?)?.state {
                ContractState::Active | ContractState::ReadyToSettle => true,
                ContractState::Settled { transaction } => !economy.is_reversed(transaction),
                _ => false,
            };
            (quote.activated && !quote.self_dealt && in_force && from_quote(w, quote).is_none())
                .then_some((quote, lot))
        })
}
/// The quotes by which `actor` buys of an organization (`Draw`), or sells to one (`Deliver`).
fn own_quotes(w: &World, actor: ObjId, kind: PaidKind) -> Vec<&Quote> {
    let own = PrincipalId::Object(actor);
    let Some(market) = w.module_state::<MarketStore>() else {
        return Vec::new();
    };
    let mut quotes: Vec<&Quote> = match kind {
        PaidKind::Deliver => market.quotes_of_seller(&own).collect(),
        PaidKind::Draw | PaidKind::Hold => market.quotes_of_buyer(&own).collect(),
    };
    let sale = |kind| kind == PaidKind::Deliver;
    quotes.retain(|quote| {
        let of_kind = |lot: &PaidLot| sale(lot.kind) == sale(kind);
        quote_actor(quote) == Some(actor) && quote.lot.as_ref().is_some_and(of_kind)
    });
    quotes
}
fn from_quote(w: &World, q: &Quote) -> Option<TradeReceipt> {
    let lot = q.lot.as_ref()?;
    lot.check().ok()?;
    let settled = q.settled?;
    let contract = q.contract?;
    if !q.activated
        || q.self_dealt
        || q.quantity == 0
        || q.price.minor() <= 0
        || !paid_transaction(w, contract.0, settled.transaction.0, settled.at)
    {
        return None;
    }
    let (actor, hold, purchase) = match (&q.buyer, &q.seller, lot.kind) {
        (
            PrincipalId::Object(actor),
            PrincipalId::Organization(_),
            PaidKind::Draw | PaidKind::Hold,
        ) if q.drawn_at.is_some() => (*actor, lot.destination.0.0.0, true),
        (PrincipalId::Organization(_), PrincipalId::Object(actor), PaidKind::Deliver)
            if lot.marker.is_some() =>
        {
            (*actor, lot.source.0.0.0, false)
        }
        _ => return None,
    };
    let receipt = TradeReceipt {
        actor,
        quote: q.id.0,
        contract: contract.0,
        transaction: settled.transaction.0,
        market: q.market.as_str().into(),
        commodity: lot.commodity.0.as_str().into(),
        quantity: q.quantity,
        hold,
        purchase,
        accepted_at: lot.accepted_at,
        settled_at: settled.at,
    };
    receipt.check().ok()?;
    Some(receipt)
}
fn apply_receipt_in_place(book: &mut TradeBook, receipt: &TradeReceipt) -> bool {
    let mut changed = false;
    for watch in &mut book.watches {
        if watch.is_satisfied() {
            continue;
        }
        changed |= watch.reopen();
        changed |= match &watch.objective {
            Objective::Trade { .. } => watch.remember_trade_lot(receipt.clone()),
            _ => watch.remember_market_lot(receipt.clone()),
        };
    }
    changed
}
/// Finishes the open trades of `actor` that their paid lots finish now.
fn finish_trades(w: &mut World, actor: ObjId) -> bool {
    let paid: BTreeSet<u64> = w
        .module_state::<TradeEvidenceStore>()
        .and_then(|store| store.books.get(&actor))
        .into_iter()
        .flat_map(|book| &book.watches)
        .filter(|watch| !watch.sales.is_empty())
        .flat_map(TradeWatch::receipts)
        .filter(|receipt| counts_for_trade(w, receipt) && paid(w, receipt))
        .map(|receipt| receipt.contract)
        .collect();
    if paid.is_empty() {
        return false;
    }
    let Some(book) = w
        .module_state_mut::<TradeEvidenceStore>()
        .and_then(|store| store.books.get_mut(&actor))
    else {
        return false;
    };
    let mut changed = false;
    for watch in &mut book.watches {
        changed |= watch.finish_trade(|receipt| paid.contains(&receipt.contract));
    }
    changed
}
/// **What the player hears of `receipt`** when it is a purchase that an open trade wants and that went
/// ashore. `None` once a trade has it, so it is said once, over a restart too, and while a hold has enough.
fn went_ashore(w: &World, receipt: &TradeReceipt) -> Option<String> {
    if counts_for_trade(w, receipt) {
        return None;
    }
    let book = w
        .module_state::<TradeEvidenceStore>()?
        .books
        .get(&receipt.actor)?;
    let trades = || {
        let watches = book.watches.iter();
        watches.filter(|watch| matches!(watch.objective, Objective::Trade { .. }))
    };
    if trades().any(|watch| watch.receipts().any(|old| old.same_as(receipt))) {
        return None;
    }
    let wants = |watch: &&TradeWatch| {
        !watch.is_satisfied()
            && watch.matches_trade_lot(receipt)
            && !watch.bought_enough(|lot| counts_for_trade(w, lot) && paid(w, lot))
    };
    let watch = trades().find(wants)?;
    let Objective::Trade { destination, .. } = &watch.objective else {
        return None;
    };
    let port = venue_name(w, &receipt.market);
    Some(format!(
        "Your {} went to {} at {port}, so they do not count for the delivery to {}. For that, buy into the hold of a ship docked at {port}.",
        goods_text(w, receipt.quantity, &receipt.commodity),
        ashore_name(w, receipt.hold),
        venue_name(w, destination)
    ))
}
/// What a player calls the vault ashore.
fn ashore_name(w: &World, vault: u64) -> &'static str {
    if crate::port::locker::is_locker(w, EndpointRef(VaultId(vault))) {
        "your locker"
    } else {
        "a vault ashore"
    }
}
/// Puts `receipt` into the book of its player. `None` when that changes nothing, else what the player
/// hears of it.
fn take_receipt(w: &mut World, receipt: &TradeReceipt) -> Option<Option<String>> {
    let line = went_ashore(w, receipt);
    w.module_state_mut::<TradeEvidenceStore>()
        .and_then(|store| store.books.get_mut(&receipt.actor))
        .is_some_and(|book| apply_receipt_in_place(book, receipt))
        .then_some(line)
}
fn record_quote(ctx: &mut Ctx<'_>, q: &Quote) {
    let Some(actor) = quote_actor(q) else {
        return;
    };
    let has_unmatched = ctx
        .w
        .module_state::<TradeEvidenceStore>()
        .and_then(|s| (!s.unreadable.contains(&actor)).then(|| s.books.get(&actor))?)
        .is_some_and(|book| book.watches.iter().any(|w| !w.is_satisfied()));
    if !has_unmatched {
        return;
    }
    let Some(receipt) = from_quote(ctx.w, q) else {
        return;
    };
    if let Some(line) = take_receipt(ctx.w, &receipt) {
        finish_trades(ctx.w, actor);
        write_book(ctx, actor);
        if let Some(line) = line {
            crate::port_tick::notify(ctx, actor, &line);
        }
        super::panel::request_push(ctx, actor);
    }
}
/// Writes the book of `actor` after a change.
fn write_book(ctx: &mut Ctx<'_>, actor: ObjId) {
    if let Some(book) = ctx
        .w
        .module_state::<TradeEvidenceStore>()
        .and_then(|store| store.books.get(&actor))
        && let Err(error) = emit_book_write(ctx.out, book)
    {
        tracing::warn!(%error, actor = actor.0, "quest trade receipts could not be retained");
    }
}
pub(crate) fn on_economic_event(ctx: &mut Ctx<'_>, event: &EconomicEvent) {
    let EconomicEvent::ContractChanged { id, .. } = event else {
        return;
    };
    let quote = ctx
        .w
        .module_state::<MarketStore>()
        .and_then(|market| {
            market
                .quote_of_contract(*id)
                .and_then(|id| market.quote(id))
        })
        .cloned();
    if let Some(quote) = quote {
        record_quote(ctx, &quote);
    }
}

/// Repair missed notifications from retained owner rows, and prefetch unresolved cold keys
/// for connected actors only, using a high-water `QuoteId` cursor and in-place mutation
/// (`P2-TSW-42`). No history is invented.
pub(crate) fn reconcile(ctx: &mut Ctx<'_>) {
    // 1. Collect unresolved settlement keys and reversal repairs ONLY for connected actors.
    let mut keys_to_resolve = Vec::new();
    let mut repair_actors = Vec::new();
    let mut reversed_txs = BTreeSet::new();
    if let Some(store) = ctx.w.module_state::<TradeEvidenceStore>() {
        let economy = ctx.w.module_state::<EconomyStore>();
        for (&actor, book) in &store.books {
            if !ctx.w.is_connected(actor) || store.unreadable.contains(&actor) {
                continue;
            }
            let mut needs_repair = false;
            for watch in &book.watches {
                if matches!(watch.objective, Objective::Trade { .. })
                    && watch.sale.is_none()
                    && watch.purchase.is_some()
                {
                    needs_repair = true;
                }
                for receipt in watch.receipts() {
                    if let Some(econ) = economy {
                        let key = mush_economy::settle_key(ContractId(receipt.contract));
                        if econ.snapshot().idempotency(&key).is_none()
                            && econ.cold_key(&key).is_none()
                        {
                            keys_to_resolve.push(key);
                        }
                        if econ
                            .snapshot()
                            .is_reversed(TransactionId(receipt.transaction))
                        {
                            reversed_txs.insert(receipt.transaction);
                            needs_repair = true;
                        }
                    }
                }
            }
            if needs_repair {
                repair_actors.push(actor);
            }
        }
    }
    for key in keys_to_resolve {
        let _ = mush_economy::resolve_idempotency(ctx, &key);
    }
    if !repair_actors.is_empty()
        && let Some(store) = ctx.w.module_state_mut::<TradeEvidenceStore>()
    {
        for actor in repair_actors {
            let Some(book) = store.books.get_mut(&actor) else {
                continue;
            };
            let mut changed = false;
            for watch in &mut book.watches {
                changed |= watch.drop_reversed(&reversed_txs);
                if !watch.is_satisfied() {
                    changed |= watch.reopen();
                }
            }
            if changed && let Err(error) = emit_book_write(ctx.out, book) {
                tracing::warn!(%error, "quest reversed trade evidence could not be repaired");
            }
        }
    }
    // 2. Scan settled MarketStore quotes ONLY when at least one connected actor has an
    //    unmatched watch, skipping quotes already below the high-water cursor unless that
    //    actor just gained a fresh watch (`needs_backfill`).
    let (unmatched_actors, backfill, high_water) = {
        let Some(store) = ctx.w.module_state::<TradeEvidenceStore>() else {
            return;
        };
        let mut unmatched = BTreeSet::new();
        for (&actor, book) in &store.books {
            if ctx.w.is_connected(actor)
                && !store.unreadable.contains(&actor)
                && book.watches.iter().any(|w| !w.is_satisfied())
            {
                unmatched.insert(actor);
            }
        }
        let backfill: BTreeSet<ObjId> = store
            .needs_backfill
            .iter()
            .copied()
            .filter(|actor| unmatched.contains(actor))
            .collect();
        (unmatched, backfill, store.last_reconciled_quote)
    };
    if !unmatched_actors.is_empty() {
        let mut matched_receipts = Vec::new();
        let mut changed_actors = BTreeSet::new();
        let mut max_settled: u64 = high_water;
        let mut min_active_unsettled: Option<u64> = None;
        if let Some(market) = ctx.w.module_state::<MarketStore>() {
            let economy = ctx.w.module_state::<EconomyStore>();
            for q in market.quotes() {
                if q.settled.is_none() {
                    if let (Some(cid), Some(econ)) = (q.contract, economy)
                        && econ.snapshot().contract(cid).is_some_and(|c| {
                            matches!(c.state, ContractState::Draft | ContractState::Active)
                        })
                    {
                        min_active_unsettled = Some(match min_active_unsettled {
                            Some(cur) => cur.min(q.id.0),
                            None => q.id.0,
                        });
                    }
                    continue;
                }
                if q.id.0 > max_settled {
                    max_settled = q.id.0;
                }
                let Some(actor) = quote_actor(q) else {
                    continue;
                };
                if !unmatched_actors.contains(&actor) {
                    continue;
                }
                if q.id.0 <= high_water && !backfill.contains(&actor) {
                    continue;
                }
                if let Some(receipt) = from_quote(ctx.w, q) {
                    matched_receipts.push(receipt);
                }
            }
        }
        let safe_hw = match min_active_unsettled {
            Some(open_id) => max_settled.min(open_id.saturating_sub(1)),
            None => max_settled,
        };
        if let Some(store) = ctx.w.module_state_mut::<TradeEvidenceStore>() {
            store.last_reconciled_quote = store.last_reconciled_quote.max(safe_hw);
            for actor in &backfill {
                store.needs_backfill.remove(actor);
            }
        }
        for receipt in &matched_receipts {
            if let Some(line) = take_receipt(ctx.w, receipt) {
                changed_actors.insert(receipt.actor);
                if let Some(line) = line {
                    crate::port_tick::notify(ctx, receipt.actor, &line);
                }
            }
        }
        // A receipt that was cold when its sale came is read by now, so every open trade is tried.
        for actor in unmatched_actors {
            if finish_trades(ctx.w, actor) {
                changed_actors.insert(actor);
            }
        }
        for actor in changed_actors {
            write_book(ctx, actor);
        }
    }
    // 3. Prefetch unresolved Co-op stake keys only for connected active pilots.
    let stakes: Vec<_> = {
        let economy = ctx.w.module_state::<EconomyStore>();
        ctx.w
            .module_state::<crate::store::TacsimStore>()
            .into_iter()
            .flat_map(|s| s.enrolments())
            .filter(|e| e.status == coop::EnrolmentStatus::Active && ctx.w.is_connected(e.pilot))
            .map(|e| coop::stake_key(ContractId(e.lease)))
            .filter(|key| {
                economy.is_none_or(|econ| {
                    econ.snapshot().idempotency(key).is_none() && econ.cold_key(key).is_none()
                })
            })
            .collect()
    };
    for key in stakes {
        let _ = mush_economy::resolve_idempotency(ctx, &key);
    }
}

fn coop_proof(w: &World, actor: ObjId) -> Option<ObjectiveProof> {
    let account = crate::port::licence::gateway_account(w, actor)?;
    let e = w
        .module_state::<crate::store::TacsimStore>()?
        .enrolments()
        .find(|e| {
            e.account == account && e.pilot == actor && e.status == coop::EnrolmentStatus::Active
        })?;
    e.check().ok()?;
    let charter = coop::live_charter(w, actor)?;
    if charter.hull != e.hull || charter.contract.0 != e.lease {
        return None;
    }
    let economy = w.module_state::<EconomyStore>()?;
    let key = coop::stake_key(ContractId(e.lease));
    let stake = economy
        .snapshot()
        .idempotency(&key)
        .or_else(|| economy.cold_key(&key).and_then(|c| c.record.as_ref()))?;
    if economy.is_frozen()
        || economy.snapshot().is_reversed(stake.transaction)
        || stake.idempotency != key
    {
        return None;
    }
    Some(ObjectiveProof::CoopEnrolment {
        actor,
        account,
        hull: e.hull,
        lease: e.lease,
        stake: stake.transaction.0,
    })
}
fn passenger_proof(
    w: &World,
    actor: ObjId,
    npc: ObjId,
    checkpoint: &Checkpoint,
) -> Option<ObjectiveProof> {
    let role = crate::port::passenger::traveller(w, npc)?;
    if !super::close_world(w, npc, actor)
        || w.get(npc)?.location != Some(checkpoint.room)
        || !crate::port::passenger::at_station(w, npc, &role.origin)
    {
        return None;
    }
    Some(ObjectiveProof::Passenger {
        actor,
        npc,
        role: role.key,
        origin: role.origin,
        destination: role.destination,
        booking: None,
    })
}
/// The proof in the player's own passage with the traveler: agreed, under way or done. A traveler
/// agrees to one only face to face, so the two have met.
pub(crate) fn booked_proof(
    bookings: &[crate::port::passenger::store::Booking],
    actor: ObjId,
    npc: ObjId,
) -> Option<ObjectiveProof> {
    let booking = bookings.iter().find(|booking| {
        booking.captain == actor
            && booking.npc == npc
            && booking.phase != crate::port::passenger::store::Phase::Cancelled
    })?;
    Some(ObjectiveProof::Passenger {
        actor,
        npc,
        role: booking.traveller_key.clone(),
        origin: booking.origin.clone(),
        destination: booking.destination.clone(),
        booking: Some(booking.id),
    })
}
/// Public presence only: private persona, memories and conversation are not
/// proof of an introduction, and the quest never summons or moves its contact.
pub(crate) fn contact_available(w: &World, npc: ObjId, room: ObjId) -> bool {
    w.get(room).is_some_and(|place| {
        place.kind == mush_core::ObjKind::Room && !place.flags.contains(mush_core::Flags::GOING)
    }) && w.get(npc).is_some_and(|object| {
        object.kind == mush_core::ObjKind::Npc
            && object.location == Some(room)
            && crate::marks::in_the_open(w, npc)
            && !mush_sim::deployed::is_custodied(w, npc)
            && object
                .attrs
                .get(mush_npc::PROFILE_ATTR)
                .and_then(|attr| attr.as_json())
                .and_then(|value| {
                    serde_json::from_value::<mush_npc::AgentProfile>(value.clone()).ok()
                })
                .is_some_and(|profile| profile.enabled && profile.validate().is_ok())
    })
}
fn contact_proof(
    w: &World,
    actor: ObjId,
    npc: ObjId,
    checkpoint: &Checkpoint,
) -> Option<ObjectiveProof> {
    if !contact_available(w, npc, checkpoint.room) || !super::close_world(w, npc, actor) {
        return None;
    }
    let proof = ObjectiveProof::Contact {
        actor,
        npc,
        name: w.get(npc)?.name.to_string(),
    };
    proof.check(&checkpoint.objective).ok()?;
    Some(proof)
}
/// An invitation can guide an unfinished passage, including an agreement made
/// before the quest. Another captain's agreement and an already arrived NPC
/// cannot be turned into fresh work by accepting this optional invitation.
pub(crate) fn paid_passage_available(
    w: &World,
    actor: ObjId,
    objective: &Objective,
    current: Option<&crate::port::passenger::store::Booking>,
) -> bool {
    use crate::port::passenger::{self, economy, store::Phase};
    let Objective::PaidPassage {
        npc,
        origin,
        destination,
    } = objective
    else {
        return false;
    };
    let Some(traveller) = passenger::traveller(w, *npc) else {
        return false;
    };
    if traveller.origin != *origin || traveller.destination != *destination {
        return false;
    }
    match current {
        None => passenger::at_station(w, *npc, origin),
        Some(booking) if booking.check().is_ok() && booking.npc == *npc => match booking.phase {
            Phase::Booked | Phase::Aboard => {
                booking.captain == actor
                    && booking.origin == *origin
                    && booking.destination == *destination
                    && booking.traveller_key == traveller.key
            }
            Phase::Cancelled => {
                economy::replaceable(w, booking) && passenger::at_station(w, *npc, origin)
            }
            Phase::Delivered => false,
        },
        Some(_) => false,
    }
}

fn passage_settlement(
    w: &World,
    booking: &crate::port::passenger::store::Booking,
) -> Option<(u64, i64)> {
    if !crate::port::passenger::economy::settled(w, booking) {
        return None;
    }
    let economy = w.module_state::<EconomyStore>()?;
    if economy.is_frozen() {
        return None;
    }
    let contract = economy.snapshot().contract(ContractId(booking.contract))?;
    let ContractState::Settled { transaction } = contract.state else {
        return None;
    };
    let key = mush_economy::settle_key(contract.id);
    let receipt = economy
        .snapshot()
        .idempotency(&key)
        .or_else(|| economy.cold_key(&key)?.record.as_ref())?;
    (receipt.idempotency == key && receipt.transaction == transaction)
        .then_some((transaction.0, receipt.posted_at))
}

/// The exact booking is separately reread through the typed family at all
/// action boundaries. This verifies its original economic consent and payment.
fn paid_passage_current(w: &World, proof: &ObjectiveProof) -> bool {
    let ObjectiveProof::PaidPassage {
        booking,
        transaction,
        settled_at,
    } = proof
    else {
        return false;
    };
    passage_settlement(w, booking) == Some((*transaction, *settled_at))
}

fn paid_passage_proof(
    ctx: &impl QuestReads,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Result<ObjectiveProof, String> {
    let Objective::PaidPassage { npc, .. } = &checkpoint.objective else {
        return Err("this checkpoint does not request a passage".into());
    };
    let booking = ctx
        .bookings()?
        .into_iter()
        .find(|booking| booking.npc == *npc)
        .ok_or("Complete the named traveler's passage and wait for the fare to settle.")?;
    let (transaction, settled_at) = passage_settlement(ctx.world(), &booking)
        .ok_or("Complete the named traveler's passage and wait for the fare to settle.")?;
    let proof = ObjectiveProof::PaidPassage {
        booking: Box::new(booking),
        transaction,
        settled_at,
    };
    proof
        .check_for(
            &checkpoint.objective,
            row.actor,
            &row.accepted,
            &Stamp::now(ctx.world()),
        )
        .map_err(|_| {
            "The named traveler must arrive on your passage after this quest was accepted."
                .to_owned()
        })?;
    Ok(proof)
}
fn commission_current(w: &World, proof: &ObjectiveProof) -> bool {
    let ObjectiveProof::SurveyCommission {
        commission,
        transaction,
        settled_at,
    } = proof
    else {
        return false;
    };
    crate::port::licence::gateway_account(w, commission.pilot) == Some(commission.account)
        && crate::port::survey::settlement(w, commission) == Some((*transaction, *settled_at))
}

fn commission_proof(ctx: &impl QuestReads, row: &QuestRecord) -> Result<ObjectiveProof, String> {
    let w = ctx.world();
    let now = Stamp::now(w);
    for commission in ctx.commissions()? {
        if let Some((transaction, settled_at)) = crate::port::survey::settlement(w, &commission) {
            let proof = ObjectiveProof::SurveyCommission {
                commission: Box::new(commission),
                transaction,
                settled_at,
            };
            if proof
                .check_for(&Objective::SurveyCommission, row.actor, &row.accepted, &now)
                .is_ok()
                && commission_current(w, &proof)
            {
                return Ok(proof);
            }
        }
    }
    Err("Complete a survey commission after accepting this quest and wait for its payment to settle. Older receipts may still be loading; ask again shortly.".into())
}

fn watch_of<'w>(
    w: &'w World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Option<&'w TradeWatch> {
    let store = w.module_state::<TradeEvidenceStore>()?;
    if store.unreadable.contains(&row.actor) {
        return None;
    }
    let book = store.books.get(&row.actor)?;
    book.check().ok()?;
    book.watches.iter().find(|watch| {
        watch.key == row.key
            && watch.checkpoint == checkpoint.id
            && watch.accepted == row.accepted
            && watch.objective == checkpoint.objective
    })
}

fn trade_proof(w: &World, row: &QuestRecord, checkpoint: &Checkpoint) -> Option<ObjectiveProof> {
    let watch = watch_of(w, row, checkpoint)?;
    if !watch.receipts().all(|receipt| paid(w, receipt)) {
        return None;
    }
    Some(ObjectiveProof::Trade {
        purchase: watch.purchase.clone()?,
        extra_purchases: watch.extra_purchases.clone(),
        sale: watch.sale.clone()?,
        extra_sales: watch.extra_sales.clone(),
    })
}

/// The paid lots that the trade `checkpoint` of `row` counts, of every hold.
pub(super) fn trade_lots(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Vec<TradeReceipt> {
    let watch = watch_of(w, row, checkpoint).into_iter();
    watch
        .flat_map(TradeWatch::receipts)
        .filter(|receipt| counts_for_trade(w, receipt) && paid(w, receipt))
        .cloned()
        .collect()
}

/// **Why what `row`'s player traded for `checkpoint` does not count.** Goods that went into a locker, and
/// trades with a person, are named when they would be enough, for then they are the whole reason. Else it
/// is that goods were bought too early, however few they are ([`bought_too_early`]). `None` once the step
/// is met, and while a deal that counts is on its way.
pub(crate) fn not_counted(
    ctx: &impl QuestReads,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
    sold_too: bool,
) -> Option<String> {
    let progress = Progress::of(ctx, row, checkpoint, false, None, &[])?;
    if progress.have + progress.pending == progress.need {
        return None;
    }
    traded_for_nothing(ctx.world(), row, checkpoint, &progress)
        .or_else(|| bought_too_early(ctx, row, checkpoint, sold_too))
}

/// What `row`'s player traded since they took the quest, and does not count, when it would be all that
/// `progress` misses.
fn traded_for_nothing(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
    progress: &Progress,
) -> Option<String> {
    let missing = progress.need - progress.have - progress.pending;
    let (purchase, market, commodity) = match &checkpoint.objective {
        Objective::Trade {
            origin,
            destination,
            commodity,
            ..
        } => {
            let purchase = progress.stage == Some(Stage::Buy);
            (
                purchase,
                if purchase { origin } else { destination },
                commodity,
            )
        }
        // What a ship holds of her own stores counts, whoever sold it.
        Objective::MarketPurchase { commodity, .. }
            if stores(w).any(|good| good.as_str() == commodity) =>
        {
            return None;
        }
        Objective::MarketPurchase {
            market, commodity, ..
        } => (true, market, commodity),
        Objective::MarketSale {
            market, commodity, ..
        } => (false, market, commodity),
        _ => return None,
    };
    let port = venue_name(w, market);
    let again = goods_text(w, missing, commodity);
    if purchase && matches!(checkpoint.objective, Objective::Trade { .. }) {
        let lots = watch_of(w, row, checkpoint)?.receipts();
        let ashore: Vec<&TradeReceipt> = lots
            .filter(|lot| !counts_for_trade(w, lot) && paid(w, lot))
            .collect();
        let units = ashore
            .iter()
            .fold(0u64, |sum, lot| sum.saturating_add(lot.quantity));
        if let Some(last) = ashore.last().filter(|_| units >= missing) {
            return Some(format!(
                "Your {} do not count: they went to {}. Buy {again} into the hold of a ship docked at {port}.",
                goods_text(w, units, commodity),
                ashore_name(w, last.hold)
            ));
        }
    }
    let units = units_with_persons(w, row, purchase, market, commodity);
    (units >= missing).then(|| {
        let units = goods_text(w, units, commodity);
        if purchase {
            format!(
                "Your {units} do not count: a person sold them to you. Buy {again} from a port house or an organization at {port}."
            )
        } else {
            format!(
                "Your {units} do not count: you sold them to a person. Sell {again} to a port house or an organization at {port}."
            )
        }
    })
}

/// What `row`'s player bought of persons at `market`, or sold to them there, since they took the quest.
fn units_with_persons(
    w: &World,
    row: &QuestRecord,
    purchase: bool,
    market: &str,
    commodity: &str,
) -> u64 {
    let own = PrincipalId::Object(row.actor);
    let Some(store) = w.module_state::<MarketStore>() else {
        return 0;
    };
    let quotes: Vec<&Quote> = if purchase {
        store.quotes_of_buyer(&own).collect()
    } else {
        store.quotes_of_seller(&own).collect()
    };
    let counts = |q: &&Quote| {
        let other = if purchase { &q.seller } else { &q.buyer };
        matches!(other, PrincipalId::Object(_))
            && *other != own
            && q.market.as_str() == market
            && q.lot.as_ref().is_some_and(|lot| {
                lot.commodity.0.as_str() == commodity && lot.accepted_at >= row.accepted.at_utc
            })
            && q.contract.zip(q.settled).is_some_and(|(contract, paid)| {
                paid_transaction(w, contract.0, paid.transaction.0, paid.at)
            })
    };
    let units = quotes.into_iter().filter(counts).map(|q| q.quantity);
    units.fold(0, u64::saturating_add)
}

/// **Why goods that `row`'s player bought for `checkpoint` do not count**: they were bought before the
/// quest was accepted. `None` for what a step counts from before, and once enough is bought since. With
/// `sold_too` also for goods that were sold since; without it only while they are in a hold.
fn bought_too_early(
    ctx: &impl Reads,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
    sold_too: bool,
) -> Option<String> {
    let w = ctx.world();
    let (market, commodity, quantity) = match &checkpoint.objective {
        Objective::Trade {
            origin,
            commodity,
            quantity,
            ..
        } => (origin, commodity, *quantity),
        Objective::MarketPurchase {
            market,
            commodity,
            quantity,
        } if !stores(w).any(|good| good.as_str() == commodity) => (market, commodity, *quantity),
        _ => return None,
    };
    let sum = |lots: &mut dyn Iterator<Item = &TradeReceipt>| -> u64 {
        lots.map(|lot| lot.quantity).fold(0, u64::saturating_add)
    };
    let trade = matches!(checkpoint.objective, Objective::Trade { .. });
    let since: Vec<&TradeReceipt> = watch_of(w, row, checkpoint)?
        .receipts()
        .filter(|lot| !trade || counts_for_trade(w, lot))
        .collect();
    let bought = sum(&mut since.iter().filter(|lot| lot.purchase).copied());
    if bought >= quantity {
        return None;
    }
    // A panel asks this again and again, so only the player's own rows, and the payment last.
    let early: Vec<TradeReceipt> = w
        .module_state::<MarketStore>()?
        .quotes_of_buyer(&PrincipalId::Object(row.actor))
        .filter(|quote| {
            quote.market.as_str() == market.as_str()
                && quote.lot.as_ref().is_some_and(|lot| {
                    lot.commodity.0.as_str() == commodity.as_str()
                        && lot.accepted_at < row.accepted.at_utc
                })
        })
        .filter_map(|quote| from_quote(w, quote))
        .collect();
    if early.is_empty() {
        return None;
    }
    let good = CanonicalId::new(commodity.as_str()).ok()?;
    let units: u64 = hulls_of(w, row.actor)
        .into_iter()
        .collect::<BTreeSet<_>>()
        .into_iter()
        .filter_map(|hull| hold_vault(w, &hull_view(w, hull)?))
        .map(|vault| {
            let of_hold = |purchase: bool| {
                let lots = since.iter().copied();
                sum(&mut lots.filter(|lot| lot.hold == vault.0 && lot.purchase == purchase))
            };
            let aboard = read_held(ctx, EndpointRef(vault), &good).unwrap_or(0);
            let sold = if sold_too { of_hold(false) } else { 0 };
            // What is left when the goods bought since are taken away.
            let before = aboard.saturating_add(sold).saturating_sub(of_hold(true));
            before.min(sum(&mut early.iter().filter(|lot| lot.hold == vault.0)))
        })
        .fold(0, u64::saturating_add);
    let goods = w
        .module_state::<crate::store::TacsimStore>()
        .and_then(crate::store::TacsimStore::goods)?;
    let port = CanonicalId::new(market.as_str()).ok()?;
    let unit = unit_of(goods, &good);
    let port = crate::port::voyage::venue_name(w, &port);
    let place = if trade {
        format!("into the hold of a ship docked at {port}")
    } else {
        format!("at {port}")
    };
    (units > 0).then(|| {
        format!(
            "Your {units} {unit} of {} do not count: you bought them before you took this job. Buy {} {unit} again {place}.",
            label_of(goods, &good),
            quantity.saturating_sub(bought),
        )
    })
}

/// **The paid lots that a purchase or a sale counts**: one that is enough by itself, else as many as it
/// takes, or all there are.
pub(super) fn market_lots(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Vec<TradeReceipt> {
    let (expected_purchase, market, commodity, quantity) = match &checkpoint.objective {
        Objective::MarketPurchase {
            market,
            commodity,
            quantity,
        } => (true, market, commodity, *quantity),
        Objective::MarketSale {
            market,
            commodity,
            quantity,
        } => (false, market, commodity, *quantity),
        _ => return Vec::new(),
    };
    let mut receipts_by_contract: BTreeMap<u64, TradeReceipt> = BTreeMap::new();
    if let Some(watch) = watch_of(w, row, checkpoint) {
        let primary_slot = if expected_purchase {
            &watch.purchase
        } else {
            &watch.sale
        };
        if let Some(primary) = primary_slot.clone()
            && paid(w, &primary)
        {
            return vec![primary];
        }
        for candidate in &watch.candidates {
            if candidate.actor == row.actor
                && candidate.purchase == expected_purchase
                && candidate.market == *market
                && candidate.commodity == *commodity
                && candidate.accepted_at >= row.accepted.at_utc
                && paid(w, candidate)
            {
                receipts_by_contract.insert(candidate.contract, candidate.clone());
            }
        }
    }
    let kind = if expected_purchase {
        PaidKind::Draw
    } else {
        PaidKind::Deliver
    };
    for quote in own_quotes(w, row.actor, kind) {
        if quote.market.as_str() == market
            && let Some(receipt) = from_quote(w, quote)
            && receipt.commodity == *commodity
            && receipt.accepted_at >= row.accepted.at_utc
        {
            receipts_by_contract
                .entry(receipt.contract)
                .or_insert(receipt);
        }
    }
    let mut lots: Vec<TradeReceipt> = receipts_by_contract.into_values().collect();
    lots.sort_by_key(|r| (r.accepted_at, r.settled_at, r.quote, r.contract));
    if let Some(single) = lots.iter().find(|r| r.quantity >= quantity) {
        return vec![single.clone()];
    }
    let mut chosen = Vec::new();
    let mut seen_quotes = BTreeSet::new();
    let mut seen_txs = BTreeSet::new();
    let mut total = 0u64;
    for lot in lots {
        if !seen_quotes.insert(lot.quote) || !seen_txs.insert(lot.transaction) {
            continue;
        }
        total = total.saturating_add(lot.quantity);
        chosen.push(lot);
        if total >= quantity || chosen.len() >= MAX_CUMULATIVE_RECEIPTS {
            break;
        }
    }
    chosen
}

/// The first of `lots` and the others, once they add up to `quantity`.
fn enough(lots: Vec<TradeReceipt>, quantity: u64) -> Option<(TradeReceipt, Vec<TradeReceipt>)> {
    let mut lots = lots.into_iter();
    let (first, more) = (lots.next()?, lots.collect::<Vec<_>>());
    (total(&first, &more) >= quantity).then_some((first, more))
}

fn market_purchase_proof(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Option<ObjectiveProof> {
    let Objective::MarketPurchase { quantity, .. } = &checkpoint.objective else {
        return None;
    };
    let (purchase, extra_purchases) = enough(market_lots(w, row, checkpoint), *quantity)?;
    Some(ObjectiveProof::MarketPurchase {
        purchase,
        extra_purchases,
    })
}

fn market_sale_proof(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Option<ObjectiveProof> {
    let Objective::MarketSale { quantity, .. } = &checkpoint.objective else {
        return None;
    };
    let (sale, extra_sales) = enough(market_lots(w, row, checkpoint), *quantity)?;
    Some(ObjectiveProof::MarketSale { sale, extra_sales })
}

/// The ships that `actor` has, on charter or their own.
fn hulls_of(w: &World, actor: ObjId) -> Vec<ObjId> {
    let mut hulls = Vec::new();
    if let Some(charter) = coop::live_charter(w, actor) {
        hulls.push(charter.hull);
    }
    if let Some(helm) = coop::helm_of(w, actor) {
        hulls.push(helm.hull);
    }
    hulls.extend(coop::trade_hulls(w, actor));
    hulls
}

/// The goods that a ship uses herself: what she burns, and what her crew eats.
fn stores(w: &World) -> impl Iterator<Item = &CanonicalId> {
    let goods = w
        .module_state::<crate::store::TacsimStore>()
        .and_then(crate::store::TacsimStore::goods);
    goods
        .into_iter()
        .flat_map(|table| &table.goods)
        .filter(|good| good.consumable.is_some())
        .map(|good| &good.id)
}

/// **What `actor`'s ships hold of the goods that they use themselves**: each ship in a dock, its
/// port's market, the good and how much of it is hers to burn or eat.
pub(crate) fn stores_aboard(ctx: &impl Reads, actor: ObjId) -> Vec<ObjectiveProof> {
    let w = ctx.world();
    let mut found = Vec::new();
    for hull in hulls_of(w, actor) {
        let Berth::Docked { def, .. } = berth_of(w, hull) else {
            continue;
        };
        let Some(hold) = hull_view(w, hull).and_then(|view| hold_vault(w, &view)) else {
            continue;
        };
        for good in stores(w) {
            let Ok(units) = read_held(ctx, EndpointRef(hold), good) else {
                continue;
            };
            found.push(ObjectiveProof::Stocked {
                actor,
                hull,
                market: def.venue.as_str().into(),
                commodity: good.as_str().into(),
                quantity: units.saturating_sub(held_for_hauls(w, hull, good)),
            });
        }
    }
    found
}

/// The most that one ship of `aboard` has of `commodity` at `market` for her own use.
pub(super) fn units_aboard(aboard: &[ObjectiveProof], market: &str, commodity: &str) -> u64 {
    let units = aboard.iter().map(|proof| match proof {
        ObjectiveProof::Stocked {
            market: at,
            commodity: good,
            quantity,
            ..
        } if at == market && good == commodity => *quantity,
        _ => 0,
    });
    units.max().unwrap_or(0)
}

/// The first of `aboard` that meets `objective`.
fn stocked_proof(aboard: &[ObjectiveProof], objective: &Objective) -> Option<ObjectiveProof> {
    aboard
        .iter()
        .find(|proof| proof.check(objective).is_ok())
        .cloned()
}

fn ship_refit_proof(w: &World, actor: ObjId, expected_unit: &str) -> Option<ObjectiveProof> {
    for hull in hulls_of(w, actor) {
        if let Some(view) = hull_view(w, hull)
            && view.unit.as_str() == expected_unit
        {
            return Some(ObjectiveProof::ShipRefit {
                actor,
                hull,
                unit: view.unit.as_str().into(),
            });
        }
    }
    None
}

/// `actor`'s prospecting license.
///
/// # Errors
///
/// The line that says why it is not in force.
fn license_proof(w: &World, actor: ObjId) -> Result<ObjectiveProof, String> {
    use crate::port::licence::{LICENCE_BOOKS_DARK, LicenceStanding, licence_gate, standing_line};
    licence_gate(w, actor, w.world_ic_now().at)
        .map(|()| ObjectiveProof::ProspectingLicense { actor })
        .map_err(|standing| match standing {
            // Without `standing_line`, which logs an error: every feed and mark asks here, on every
            // port tick.
            LicenceStanding::Unreadable => LICENCE_BOOKS_DARK.to_owned(),
            standing => standing_line(w, actor, &standing)
                .unwrap_or_else(|| "Get a prospecting license first: +license/buy go.".to_owned()),
        })
}

/// The first rig in the bay of `actor`'s ship that can do a mining trip: its lease stands, it is
/// no wreck, and it carries a scanner and a drill.
fn rig_aboard_proof(w: &World, actor: ObjId) -> Option<ObjectiveProof> {
    use crate::port::tv::{in_bay_of, wrecked};
    use crate::surface::act::{lease_gate, operator_rigs, rig_drill_id, rig_scanner_id};
    operator_rigs(w, actor)
        .into_iter()
        .find(|rig| {
            lease_gate(w, &rig.record).is_ok()
                && hull_view(w, rig.hull).is_some_and(|view| in_bay_of(w, &view, rig.tv))
                && !wrecked(w, rig.tv)
                && rig_scanner_id(w, rig.tv).is_some()
                && rig_drill_id(w, rig.tv).is_some()
        })
        .map(|rig| ObjectiveProof::RigAboard {
            actor,
            hull: rig.hull,
            rig: rig.tv,
            mark: rig.mark,
        })
}

pub(crate) fn checkpoint_live_ready(
    w: &World,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
    survey_book: Option<&SurveyEvidenceBook>,
    bookings: &[crate::port::passenger::store::Booking],
    commissions: &[SurveyRecord],
    aboard: &[ObjectiveProof],
) -> bool {
    let now = Stamp::now(w);
    match &checkpoint.objective {
        Objective::Observation => {
            w.get(row.actor).and_then(|p| p.location) == Some(checkpoint.room)
                && super::detail(w, checkpoint).is_some()
        }
        Objective::CoopEnrolment => coop_proof(w, row.actor).is_some(),
        Objective::Passenger { npc } => {
            passenger_proof(w, row.actor, *npc, checkpoint).is_some()
                || booked_proof(bookings, row.actor, *npc).is_some()
        }
        Objective::Contact { npc } => contact_proof(w, row.actor, *npc, checkpoint).is_some(),
        Objective::Trade { .. } => trade_proof(w, row, checkpoint).is_some(),
        Objective::MarketPurchase { .. } => {
            market_purchase_proof(w, row, checkpoint).is_some()
                || stocked_proof(aboard, &checkpoint.objective).is_some()
        }
        Objective::MarketSale { .. } => market_sale_proof(w, row, checkpoint).is_some(),
        Objective::WorksOrder { .. } => works::proof(w, row, &checkpoint.objective).is_some(),
        Objective::ShipRefit { unit } => ship_refit_proof(w, row.actor, unit).is_some(),
        Objective::ProspectingLicense => license_proof(w, row.actor).is_ok(),
        Objective::RigAboard => rig_aboard_proof(w, row.actor).is_some(),
        Objective::Survey { mode } => survey_book.is_some_and(|book| {
            book.check().is_ok()
                && book.actor == row.actor
                && book.get(mode).is_some_and(|receipt| {
                    ObjectiveProof::Survey {
                        receipt: receipt.clone(),
                    }
                    .check_for(&checkpoint.objective, row.actor, &row.accepted, &now)
                    .is_ok()
                })
        }),
        Objective::SurfaceMine {
            commodity,
            quantity,
        } => mined_since(w, row, commodity, survey_book)
            .is_some_and(|receipt| receipt.quantity >= *quantity),
        Objective::PaidPassage { npc, .. } => bookings.iter().any(|booking| {
            booking.npc == *npc
                && passage_settlement(w, booking).is_some_and(|(transaction, settled_at)| {
                    ObjectiveProof::PaidPassage {
                        booking: Box::new(booking.clone()),
                        transaction,
                        settled_at,
                    }
                    .check_for(&checkpoint.objective, row.actor, &row.accepted, &now)
                    .is_ok()
                })
        }),
        Objective::SurveyCommission => commissions.iter().any(|commission| {
            crate::port::survey::settlement(w, commission).is_some_and(
                |(transaction, settled_at)| {
                    let proof = ObjectiveProof::SurveyCommission {
                        commission: Box::new(commission.clone()),
                        transaction,
                        settled_at,
                    };
                    proof
                        .check_for(&Objective::SurveyCommission, row.actor, &row.accepted, &now)
                        .is_ok()
                        && commission_current(w, &proof)
                },
            )
        }),
    }
}

/// The last cycle of `commodity` in `book`, when `row`'s player mined it since they accepted the quest.
pub(super) fn mined_since<'b>(
    w: &World,
    row: &QuestRecord,
    commodity: &str,
    book: Option<&'b SurveyEvidenceBook>,
) -> Option<&'b MineReceipt> {
    let book = book.filter(|book| book.check().is_ok() && book.actor == row.actor)?;
    book.mined(commodity)
        .filter(|receipt| receipt.between(row.actor, &row.accepted, &Stamp::now(w)))
}

/// So much of a good, as a player reads it: `6 t of carbon ore`.
fn goods_text(w: &World, quantity: u64, good: &str) -> String {
    let goods = w
        .module_state::<crate::store::TacsimStore>()
        .and_then(crate::store::TacsimStore::goods);
    let Some((goods, id)) = goods.zip(CanonicalId::new(good).ok()) else {
        return format!("{quantity} {good}");
    };
    let label = crate::port::board::label_of(goods, &id);
    // The label goes on with how the good is packed: `carbon ore, run-of-mine`.
    let name = label.split(',').next().unwrap_or(good);
    let unit = crate::port::board::unit_of(goods, &id);
    format!("{quantity} {unit} of {name}")
}

/// What the receipts of a proof add up to.
fn total(first: &TradeReceipt, more: &[TradeReceipt]) -> u64 {
    let lots = std::iter::once(first).chain(more);
    lots.map(|lot| lot.quantity).fold(0, u64::saturating_add)
}

/// What a check of `checkpoint` records for the row's own character now.
///
/// # Errors
///
/// The line that `+quest/check` answers.
pub(crate) fn capture(
    ctx: &impl QuestReads,
    row: &QuestRecord,
    checkpoint: &Checkpoint,
) -> Result<CheckEvidence, String> {
    let w = ctx.world();
    let proof = match &checkpoint.objective {
        Objective::Observation => None,
        Objective::CoopEnrolment => Some(
            coop_proof(w, row.actor).ok_or("Your own paid Co-op charter must be in force.")?,
        ),
        Objective::Passenger { npc } => {
            let met = (ctx.perceives(row.actor, *npc) && ctx.perceives(*npc, row.actor))
                .then(|| passenger_proof(w, row.actor, *npc, checkpoint))
                .flatten();
            Some(
                met.or_else(|| {
                    booked_proof(&super::bookings_for(ctx, checkpoint), row.actor, *npc)
                })
                .ok_or("Meet the traveler at the named bar first.")?,
            )
        }
        Objective::Contact { npc } => {
            if !ctx.perceives(row.actor, *npc) || !ctx.perceives(*npc, row.actor) {
                return Err("Meet the named contact in person first.".into());
            }
            Some(
                contact_proof(w, row.actor, *npc, checkpoint)
                    .ok_or("Meet the named contact at the specified place first.")?,
            )
        }
        Objective::PaidPassage { .. } => Some(paid_passage_proof(ctx, row, checkpoint)?),
        Objective::SurveyCommission => Some(commission_proof(ctx, row)?),
        Objective::Trade { .. } => Some(trade_proof(w, row, checkpoint).ok_or_else(|| {
            not_counted(ctx, row, checkpoint, true).unwrap_or_else(|| {
                "Complete the paid purchase and later delivery sale after accepting this lesson."
                    .into()
            })
        })?),
        Objective::MarketPurchase {
            market,
            commodity,
            quantity,
        } => {
            let aboard = stores_aboard(ctx, row.actor);
            let proof = market_purchase_proof(w, row, checkpoint)
                .or_else(|| stocked_proof(&aboard, &checkpoint.objective));
            Some(proof.ok_or_else(|| {
                if let Some(why) = not_counted(ctx, row, checkpoint, false) {
                    return why;
                }
                let aboard = if stores(w).any(|good| good.as_str() == commodity) {
                    " What your ship already holds in a dock there counts."
                } else {
                    ""
                };
                let wanted = goods_text(w, *quantity, commodity);
                let market = venue_name(w, market);
                format!(
                    "Buy at least {wanted} at {market} after accepting this quest and wait for payment to settle.{aboard}"
                )
            })?)
        }
        Objective::MarketSale {
            market,
            commodity,
            quantity,
        } => Some(market_sale_proof(w, row, checkpoint).ok_or_else(|| {
            if let Some(why) = not_counted(ctx, row, checkpoint, false) {
                return why;
            }
            let wanted = goods_text(w, *quantity, commodity);
            let market = venue_name(w, market);
            format!(
                "Sell at least {wanted} at {market} after accepting this quest and wait for payment to settle."
            )
        })?),
        Objective::WorksOrder {
            market,
            recipe,
            runs,
        } => {
            let proof = works::proof(w, row, &checkpoint.objective);
            Some(proof.ok_or_else(|| {
                let market = venue_name(w, market);
                format!(
                    "Have {runs} runs of {recipe} made at the works of {market} after accepting this quest (+works/order {recipe} {runs}), and collect them."
                )
            })?)
        }
        Objective::ShipRefit { unit } => Some(ship_refit_proof(w, row.actor, unit).ok_or(
            "Refit your Dray into a Dray-P prospector at the Co-op Registry (+coop/refit prospector) first.",
        )?),
        Objective::ProspectingLicense => Some(license_proof(w, row.actor)?),
        Objective::RigAboard => Some(rig_aboard_proof(w, row.actor).ok_or(
            "No mining rig is in your bay. Lease one in the Exchange Hall: +tv/lease go.",
        )?),
        Objective::Survey { mode } => {
            let handles = w
                .module_state::<PortHandles>()
                .ok_or("survey evidence unavailable")?;
            let book = ctx
                .record(&handles.families.quest_survey_evidence, &row.actor)
                .map_err(|_| "survey evidence unreadable")?
                .ok_or("Complete the requested survey after accepting this lesson.")?;
            book.check()?;
            if book.actor != row.actor {
                return Err("survey evidence actor mismatch".into());
            }
            Some(ObjectiveProof::Survey {
                receipt: book
                    .get(mode)
                    .cloned()
                    .ok_or("Complete the requested survey after accepting this lesson.")?,
            })
        }
        Objective::SurfaceMine {
            commodity,
            quantity,
        } => {
            let wanted = goods_text(w, *quantity, commodity);
            let handles = w
                .module_state::<PortHandles>()
                .ok_or("mining evidence unavailable")?;
            let book = ctx
                .record(&handles.families.quest_survey_evidence, &row.actor)
                .map_err(|_| "mining evidence unreadable")?
                .ok_or_else(|| {
                    format!(
                        "Mine at least {wanted} at a surface landing site after accepting this quest."
                    )
                })?;
            book.check()?;
            if book.actor != row.actor {
                return Err("mining evidence actor mismatch".into());
            }
            Some(ObjectiveProof::SurfaceMine {
                receipt: book.mined(commodity).cloned().ok_or_else(|| {
                    format!(
                        "Mine at least {wanted} at a surface landing site after accepting this quest."
                    )
                })?,
            })
        }
    };
    let at = Stamp::now(w);
    if let Some(proof) = &proof {
        proof.check_for(&checkpoint.objective, row.actor, &row.accepted, &at)?;
    }
    let detail_text = match &proof {
        None => {
            if w.get(row.actor).and_then(|p| p.location) != Some(checkpoint.room) {
                return Err("Visit the named place first.".into());
            }
            super::detail(w, checkpoint).ok_or("The public detail is unavailable.")?
        }
        Some(ObjectiveProof::CoopEnrolment { .. }) => {
            "Your own Co-op enrollment has a paid stake and a live charter.".into()
        }
        Some(ObjectiveProof::Passenger {
            origin,
            destination,
            booking,
            ..
        }) => {
            let met = match booking {
                Some(_) => "You agreed a passage with the traveler.",
                None => "You met the traveler in person.",
            };
            let (origin, destination) = (venue_name(w, origin), venue_name(w, destination));
            format!("{met} Their public route is {origin} to {destination}.")
        }
        Some(ObjectiveProof::Trade {
            purchase,
            extra_purchases,
            sale,
            extra_sales,
        }) => format!(
            "Paid purchase of {} at {}, followed by a paid delivery sale of {} at {} from the same hold.",
            goods_text(w, total(purchase, extra_purchases), &purchase.commodity),
            venue_name(w, &purchase.market),
            goods_text(w, total(sale, extra_sales), &sale.commodity),
            venue_name(w, &sale.market)
        ),
        Some(ObjectiveProof::MarketPurchase {
            purchase,
            extra_purchases,
        }) => {
            format!(
                "Paid purchase of {} at {} settled.",
                goods_text(w, total(purchase, extra_purchases), &purchase.commodity),
                venue_name(w, &purchase.market)
            )
        }
        Some(ObjectiveProof::Stocked {
            market,
            commodity,
            quantity,
            ..
        }) => format!(
            "Your ship at {} has {} aboard.",
            venue_name(w, market),
            goods_text(w, *quantity, commodity)
        ),
        Some(ObjectiveProof::MarketSale { sale, extra_sales }) => {
            format!(
                "Paid sale of {} at {} settled.",
                goods_text(w, total(sale, extra_sales), &sale.commodity),
                venue_name(w, &sale.market)
            )
        }
        Some(ObjectiveProof::WorksOrder {
            market,
            recipe,
            orders,
            ..
        }) => format!(
            "You had {} runs of {recipe} made at the works of {} and collected them.",
            works::runs(orders),
            venue_name(w, market)
        ),
        Some(ObjectiveProof::ShipRefit { unit, .. }) => {
            format!("Your active ship is refitted to {unit}.")
        }
        Some(ObjectiveProof::ProspectingLicense { .. }) => {
            "You hold a prospecting license in force.".into()
        }
        Some(ObjectiveProof::RigAboard { mark, .. }) => {
            format!("Rig {mark} is in your ship's bay.")
        }
        Some(ObjectiveProof::Survey { receipt }) => format!(
            "Your rig completed a {} at {} after this lesson was accepted.",
            receipt.mode,
            site_name(w, &receipt.site)
        ),
        Some(ObjectiveProof::SurfaceMine { receipt }) => format!(
            "Your rig mined {} at {} after this quest was accepted.",
            goods_text(w, receipt.quantity, &receipt.commodity),
            site_name(w, &receipt.site)
        ),
        Some(ObjectiveProof::Contact { name, .. }) => {
            format!("You acknowledged meeting {name} in person at the named place.")
        }
        Some(ObjectiveProof::SurveyCommission { commission, .. }) => format!(
            "You completed survey commission {} after accepting this quest, and its original reward was paid.",
            commission.offer.as_str()
        ),
        Some(ObjectiveProof::PaidPassage { booking, .. }) => format!(
            "Your agreed passage carried the named traveler from {} to {} after this quest was accepted, and its fare was paid.",
            venue_name(w, &booking.origin),
            venue_name(w, &booking.destination)
        ),
    };
    Ok(CheckEvidence {
        checkpoint: checkpoint.id.clone(),
        room: checkpoint.room,
        detail_hash: super::model::detail_hash(&detail_text)?,
        detail_text,
        at,
        proof,
    })
}

pub(crate) fn guard(w: &World, row: &QuestRecord, evidence: &CheckEvidence) -> bool {
    let Some(checkpoint) = row
        .definition
        .checkpoints
        .iter()
        .find(|c| c.id == evidence.checkpoint)
    else {
        return false;
    };
    if evidence.check().is_err() || evidence.room != checkpoint.room {
        return false;
    }
    let Some(proof) = &evidence.proof else {
        return checkpoint.objective == Objective::Observation
            && w.get(row.actor).and_then(|p| p.location) == Some(checkpoint.room)
            && super::detail(w, checkpoint).as_deref() == Some(evidence.detail_text.as_str());
    };
    if proof
        .check_for(
            &checkpoint.objective,
            row.actor,
            &row.accepted,
            &evidence.at,
        )
        .is_err()
    {
        return false;
    }
    match proof {
        ObjectiveProof::CoopEnrolment { .. } => coop_proof(w, row.actor).as_ref() == Some(proof),
        ObjectiveProof::ShipRefit { unit, .. } => {
            ship_refit_proof(w, row.actor, unit).as_ref() == Some(proof)
        }
        ObjectiveProof::WorksOrder { .. } => {
            works::proof(w, row, &checkpoint.objective).as_ref() == Some(proof)
        }
        ObjectiveProof::ProspectingLicense { .. } => license_proof(w, row.actor).is_ok(),
        ObjectiveProof::RigAboard { .. } => rig_aboard_proof(w, row.actor).as_ref() == Some(proof),
        // The provider rereads the exact booking at all three action boundaries.
        ObjectiveProof::Passenger {
            booking: Some(_), ..
        } => true,
        ObjectiveProof::Passenger { npc, .. } => {
            passenger_proof(w, row.actor, *npc, checkpoint).as_ref() == Some(proof)
        }
        ObjectiveProof::Contact { npc, .. } => {
            contact_proof(w, row.actor, *npc, checkpoint).as_ref() == Some(proof)
        }
        ObjectiveProof::PaidPassage { .. } => paid_passage_current(w, proof),
        ObjectiveProof::SurveyCommission { .. } => commission_current(w, proof),
        ObjectiveProof::Trade { .. } => trade_proof(w, row, checkpoint).as_ref() == Some(proof),
        ObjectiveProof::MarketPurchase { .. } => {
            market_purchase_proof(w, row, checkpoint).as_ref() == Some(proof)
        }
        ObjectiveProof::MarketSale { .. } => {
            market_sale_proof(w, row, checkpoint).as_ref() == Some(proof)
        }
        // The command has just read the ship's stores. World cannot, and what she burns after that
        // does not undo the check.
        ObjectiveProof::Stocked { hull, .. } => hulls_of(w, row.actor).contains(hull),
        // The provider additionally rereads the exact typed survey/mining slot at all
        // three action boundaries; World alone cannot manufacture that read.
        ObjectiveProof::Survey { .. } | ObjectiveProof::SurfaceMine { .. } => true,
    }
}

/// A later reversal cannot turn acknowledged paid work into an unpaid reward.
/// Survey receipts, once acknowledged, remain historical evidence even when the
/// operator performs another survey and advances the latest-receipt slots.
pub(crate) fn completion_ready(w: &World, row: &QuestRecord) -> bool {
    row.checks.iter().all(|evidence| match &evidence.proof {
        Some(proof @ ObjectiveProof::PaidPassage { .. }) => paid_passage_current(w, proof),
        Some(proof @ ObjectiveProof::SurveyCommission { .. }) => commission_current(w, proof),
        Some(ObjectiveProof::Trade {
            purchase,
            extra_purchases,
            sale,
            extra_sales,
        }) => [purchase, sale]
            .into_iter()
            .chain(extra_purchases)
            .chain(extra_sales)
            .all(|r| paid(w, r)),
        Some(ObjectiveProof::MarketPurchase {
            purchase,
            extra_purchases,
        }) => std::iter::once(purchase)
            .chain(extra_purchases.iter())
            .all(|r| paid(w, r)),
        Some(ObjectiveProof::MarketSale { sale, extra_sales }) => std::iter::once(sale)
            .chain(extra_sales.iter())
            .all(|r| paid(w, r)),
        _ => true,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_fit_out_proof_is_the_pilots_own_and_counts_from_before_the_quest() {
        let at = |at| Stamp {
            at_ic: at,
            at_utc: at,
        };
        let license = ObjectiveProof::ProspectingLicense { actor: ObjId(7) };
        let rig = |mark: &str| ObjectiveProof::RigAboard {
            actor: ObjId(7),
            hull: ObjId(20),
            rig: ObjId(30),
            mark: mark.into(),
        };
        for (proof, objective, other) in [
            (license, Objective::ProspectingLicense, Objective::RigAboard),
            (
                rig("OW-01"),
                Objective::RigAboard,
                Objective::ProspectingLicense,
            ),
        ] {
            let valid = |objective: &Objective, actor, checked| {
                proof
                    .check_for(objective, actor, &at(40), &at(checked))
                    .is_ok()
            };
            assert!(valid(&objective, ObjId(7), 40));
            assert!(!valid(&objective, ObjId(8), 40), "somebody else's");
            assert!(!valid(&objective, ObjId(7), 39), "before the quest");
            assert!(!valid(&other, ObjId(7), 40));
        }
        assert!(rig(" ").check(&Objective::RigAboard).is_err());
        assert!(rig(&"x".repeat(65)).check(&Objective::RigAboard).is_err());
    }

    #[test]
    fn commissioned_work_requires_this_pilots_later_completion_and_bounded_payment() {
        let commission = super::super::model::tests::commission();
        let accepted = Stamp {
            at_ic: 40,
            at_utc: 40,
        };
        let checked = Stamp {
            at_ic: 60,
            at_utc: 60,
        };
        let proof = ObjectiveProof::SurveyCommission {
            commission: Box::new(commission.clone()),
            transaction: 0,
            settled_at: 55,
        };
        let valid = |proof: &ObjectiveProof, actor, accepted: &Stamp, checked: &Stamp| {
            proof
                .check_for(&Objective::SurveyCommission, actor, accepted, checked)
                .is_ok()
        };
        assert!(valid(&proof, commission.pilot, &accepted, &checked));
        assert!(!valid(&proof, ObjId(999), &accepted, &checked));
        for at_ic in [50, 51] {
            assert!(!valid(
                &proof,
                commission.pilot,
                &Stamp { at_ic, at_utc: 40 },
                &checked
            ));
        }
        assert!(!valid(
            &proof,
            commission.pilot,
            &Stamp {
                at_ic: 40,
                at_utc: 51
            },
            &checked
        ));
        assert!(!valid(
            &proof,
            commission.pilot,
            &accepted,
            &Stamp {
                at_ic: 49,
                at_utc: 60
            }
        ));
        assert!(!valid(
            &proof,
            commission.pilot,
            &accepted,
            &Stamp {
                at_ic: 60,
                at_utc: 54
            }
        ));
        let mut unpaid = proof.clone();
        if let ObjectiveProof::SurveyCommission { settled_at, .. } = &mut unpaid {
            *settled_at = 49;
        }
        assert!(!valid(&unpaid, commission.pilot, &accepted, &checked));
        let mut partial = proof.clone();
        if let ObjectiveProof::SurveyCommission { commission, .. } = &mut partial {
            commission.coverage[0] = 0;
            commission.completed = None;
        }
        assert!(!valid(&partial, commission.pilot, &accepted, &checked));
        let mut cancelled = partial;
        if let ObjectiveProof::SurveyCommission { commission, .. } = &mut cancelled {
            commission.cancelled = Some(crate::surface::survey::SurveyCancellation {
                at_ic: 50,
                at_utc: 50,
            });
        }
        assert!(!valid(&cancelled, commission.pilot, &accepted, &checked));
        assert!(!commission_current(&World::new_minimal(), &proof));
        let encoded = serde_json::to_value(&proof).unwrap();
        assert_eq!(encoded["kind"], "survey_commission");
        assert!(encoded["commission"].get("standing").is_none());
        assert_eq!(
            serde_json::from_value::<ObjectiveProof>(encoded).unwrap(),
            proof
        );
    }

    #[test]
    fn paid_passage_proof_requires_a_later_arrival_by_this_captain_and_settled_fare() {
        let booking = super::super::model::tests::record().passage.unwrap();
        let objective = Objective::PaidPassage {
            npc: booking.npc,
            origin: booking.origin.clone(),
            destination: booking.destination.clone(),
        };
        let accepted = Stamp {
            at_ic: 40,
            at_utc: 40,
        };
        let checked = Stamp {
            at_ic: 60,
            at_utc: 60,
        };
        let proof = ObjectiveProof::PaidPassage {
            booking: Box::new(booking.clone()),
            transaction: 0,
            settled_at: 55,
        };
        // A booking and departure may predate this optional invitation.
        assert!(
            proof
                .check_for(&objective, booking.captain, &accepted, &checked)
                .is_ok()
        );
        for at in [50, 51] {
            assert!(
                proof
                    .check_for(
                        &objective,
                        booking.captain,
                        &Stamp {
                            at_ic: at,
                            at_utc: 40
                        },
                        &checked
                    )
                    .is_err()
            );
        }
        assert!(
            proof
                .check_for(&objective, ObjId(999), &accepted, &checked)
                .is_err()
        );
        assert!(
            proof
                .check_for(
                    &objective,
                    booking.captain,
                    &accepted,
                    &Stamp {
                        at_ic: 49,
                        at_utc: 60
                    }
                )
                .is_err()
        );
        assert!(
            proof
                .check_for(
                    &objective,
                    booking.captain,
                    &accepted,
                    &Stamp {
                        at_ic: 60,
                        at_utc: 54
                    }
                )
                .is_err()
        );
        assert!(
            proof
                .check(&Objective::PaidPassage {
                    npc: booking.npc,
                    origin: "ceres".into(),
                    destination: "stickney".into()
                })
                .is_err()
        );
        assert!(
            Objective::PaidPassage {
                npc: booking.npc,
                origin: "ceres".into(),
                destination: "ceres".into()
            }
            .check()
            .is_err()
        );
        assert!(
            ObjectiveProof::PaidPassage {
                booking: Box::new(booking.clone()),
                transaction: 0,
                settled_at: 49
            }
            .check(&objective)
            .is_err()
        );
        let mut aboard = booking.clone();
        aboard.phase = crate::port::passenger::store::Phase::Aboard;
        aboard.delivered = None;
        aboard.check().unwrap();
        assert!(
            ObjectiveProof::PaidPassage {
                booking: Box::new(aboard),
                transaction: 0,
                settled_at: 55
            }
            .check(&objective)
            .is_err()
        );
    }

    fn contact_fixture() -> (World, QuestRecord, CheckEvidence, ObjId) {
        use super::super::model::{Prerequisite, QuestDef};
        use mush_core::{Attr, GOD, ObjKind};
        let mut w = World::new_minimal();
        let room = w.create(ObjKind::Room, "Desk", GOD, None).unwrap();
        let elsewhere = w.create(ObjKind::Room, "Elsewhere", GOD, None).unwrap();
        let actor = w
            .create(ObjKind::Player, "Captain", GOD, Some(room))
            .unwrap();
        let npc = w.create(ObjKind::Npc, "Contact", GOD, Some(room)).unwrap();
        w.set_connected(actor, true);
        w.set_attr(
            npc,
            mush_npc::PROFILE_ATTR,
            Attr::json(serde_json::json!(mush_npc::AgentProfile::default()), GOD),
        )
        .unwrap();
        let checkpoint = Checkpoint {
            id: "contact".into(),
            title: "Meet the contact".into(),
            room_pack: "test.station".into(),
            room_entry: "room.desk".into(),
            room,
            detail: String::new(),
            objective: Objective::Contact { npc },
            instructions: "Meet the contact at their desk.".into(),
        };
        let proof = contact_proof(&w, actor, npc, &checkpoint).unwrap();
        let row = QuestRecord {
            schema: 1,
            key: QuestKey {
                source: "test/quest.contact".into(),
                booking: None,
                actor: Some(actor),
            },
            revision: 1,
            actor,
            npc,
            passage: None,
            prerequisite_receipt: None,
            definition: QuestDef {
                schema: 1,
                key: "test/quest.contact".into(),
                title: "A local introduction".into(),
                introduction: "Meet the contact at their desk.".into(),
                destination: "ceres".into(),
                prerequisite: Prerequisite::Open,
                choice: None,
                category: None,
                reward_summary: None,
                turn_in_npc: None,
                turn_in_destination: None,
                allow_restart: false,
                checkpoints: vec![checkpoint],
                completion: "The captain met the contact in person.".into(),
            },
            accepted: Stamp {
                at_utc: 10,
                at_ic: 10,
            },
            checks: Vec::new(),
            completed: None,
            closed: None,
            restart_count: 0,
        };
        let detail_text =
            "You acknowledged meeting Contact in person at the named place.".to_owned();
        let evidence = CheckEvidence {
            checkpoint: "contact".into(),
            room,
            detail_hash: super::super::model::detail_hash(&detail_text).unwrap(),
            detail_text,
            at: Stamp {
                at_utc: 11,
                at_ic: 11,
            },
            proof: Some(proof),
        };
        row.check().unwrap();
        (w, row, evidence, elsewhere)
    }

    #[test]
    fn contact_proof_requires_exact_actor_target_and_fresh_acknowledgement() {
        let (w, row, evidence, _) = contact_fixture();
        let proof = evidence.proof.as_ref().unwrap();
        let objective = &row.definition.checkpoints[0].objective;
        assert!(
            proof
                .check_for(objective, row.actor, &row.accepted, &evidence.at)
                .is_ok()
        );
        assert!(guard(&w, &row, &evidence));
        assert!(proof.check(&Objective::Contact { npc: row.actor }).is_err());
        assert!(proof.check(&Objective::Passenger { npc: row.npc }).is_err());
        assert!(Objective::Contact { npc: ObjId(0) }.check().is_err());
        assert!(
            proof
                .check_for(objective, row.npc, &row.accepted, &evidence.at)
                .is_err()
        );
        assert!(
            proof
                .check_for(
                    objective,
                    row.actor,
                    &row.accepted,
                    &Stamp {
                        at_utc: 9,
                        at_ic: 11
                    }
                )
                .is_err()
        );
        for name in [
            "".to_owned(),
            " ".to_owned(),
            "x".repeat(129),
            "bad\0name".to_owned(),
        ] {
            assert!(
                ObjectiveProof::Contact {
                    actor: row.actor,
                    npc: row.npc,
                    name
                }
                .check(objective)
                .is_err()
            );
        }
    }

    #[test]
    fn contact_guard_rejects_departed_hidden_disabled_and_changed_contacts() {
        use mush_core::{Attr, Flags, GOD, ObjKind};
        for change in 0..9 {
            let (mut w, row, evidence, elsewhere) = contact_fixture();
            match change {
                0 => w.move_to(row.npc, elsewhere).unwrap(),
                1 => w.get_mut(row.npc).unwrap().flags.insert(Flags::DARK),
                2 => w.get_mut(row.npc).unwrap().flags.insert(Flags::GOING),
                3 => w.get_mut(row.npc).unwrap().kind = ObjKind::Thing,
                4 => {
                    w.remove_attr(row.npc, mush_npc::PROFILE_ATTR).unwrap();
                }
                5 => {
                    w.set_attr(
                        row.npc,
                        mush_npc::PROFILE_ATTR,
                        Attr::json(serde_json::json!({"enabled": false}), GOD),
                    )
                    .unwrap();
                }
                6 => w.set_name(row.npc, "Changed identity").unwrap(),
                7 => w.set_connected(row.actor, false),
                8 => w.move_to(row.actor, elsewhere).unwrap(),
                _ => {}
            }
            assert!(!guard(&w, &row, &evidence), "change {change}");
        }
        let (w, row, _, _) = contact_fixture();
        assert!(
            contact_proof(
                &w,
                row.actor,
                ObjId(u32::MAX),
                &row.definition.checkpoints[0]
            )
            .is_none()
        );
    }

    fn survey(mode: &str) -> SurveyReceipt {
        SurveyReceipt {
            actor: ObjId(7),
            tv: ObjId(8),
            ordinal: 1,
            site: CanonicalId::new("ahuna").unwrap(),
            mode: mode.into(),
            started_ic: 101,
            due_ic: 110,
            at_utc: 20,
        }
    }
    fn trade(purchase: bool) -> TradeReceipt {
        TradeReceipt {
            actor: ObjId(7),
            quote: u64::from(!purchase),
            contract: u64::from(!purchase),
            transaction: u64::from(!purchase),
            market: if purchase { "stickney" } else { "ceres" }.into(),
            commodity: "industrial_parts".into(),
            quantity: 1,
            hold: 0,
            purchase,
            accepted_at: if purchase { 10 } else { 20 },
            settled_at: if purchase { 15 } else { 25 },
        }
    }
    fn objective() -> Objective {
        Objective::Trade {
            origin: "stickney".into(),
            destination: "ceres".into(),
            commodity: "industrial_parts".into(),
            quantity: 1,
        }
    }
    fn trade_watch() -> TradeWatch {
        TradeWatch {
            key: QuestKey {
                source: "test/quest.trade".into(),
                booking: None,
                actor: Some(ObjId(7)),
            },
            checkpoint: "trade".into(),
            accepted: Stamp {
                at_utc: 10,
                at_ic: 10,
            },
            objective: objective(),
            candidates: Vec::new(),
            sales: Vec::new(),
            purchase: None,
            extra_purchases: Vec::new(),
            sale: None,
            extra_sales: Vec::new(),
        }
    }

    #[test]
    fn unmatched_purchases_keep_old_and_replacement_hulls_until_a_pair_is_paid() {
        let old_hull = trade(true);
        let replacement_hull = TradeReceipt {
            hold: 5,
            quote: 2,
            contract: 2,
            transaction: 2,
            accepted_at: 16,
            settled_at: 18,
            ..trade(true)
        };
        let mut watch = trade_watch();
        watch.remember_trade_lot(old_hull.clone());
        watch.remember_trade_lot(replacement_hull.clone());
        assert_eq!(watch.candidates.len(), 2);
        assert!(!watch.finish_trade(|_| true), "nothing is sold");
        assert!(watch.purchase.is_none());

        let mut using_original = watch.clone();
        using_original.remember_trade_lot(trade(false));
        assert!(using_original.finish_trade(|_| true));
        assert_eq!(using_original.purchase, Some(old_hull));
        assert!(using_original.candidates.is_empty() && using_original.sales.is_empty());

        let sale = TradeReceipt {
            hold: 5,
            quote: 3,
            contract: 3,
            transaction: 3,
            ..trade(false)
        };
        watch.remember_trade_lot(sale.clone());
        assert!(
            !watch.finish_trade(|_| false),
            "an unpaid or reversed candidate cannot complete the pair"
        );
        assert!(watch.finish_trade(|_| true));
        assert_eq!(watch.purchase, Some(replacement_hull));
        assert_eq!(watch.sale, Some(sale));
        let frozen = watch.clone();
        watch.remember_trade_lot(TradeReceipt {
            hold: 99,
            quote: 99,
            contract: 99,
            transaction: 99,
            ..trade(true)
        });
        watch.remember_trade_lot(trade(false));
        watch.finish_trade(|_| true);
        assert_eq!(watch, frozen, "the first completed pair is permanent");
    }

    /// **A quest counts what is bought of an organization and sold to one**, a drawn purchase and a sealed
    /// lot alike, and nothing that a person sells or buys.
    #[test]
    fn a_quest_counts_trades_with_an_organization_only() {
        let (person, organization) = (
            serde_json::json!({"Object": 5}),
            serde_json::json!({"Organization": 1}),
        );
        let own = serde_json::json!({"Object": 7});
        let player = |buyer: &Value, seller: &Value, kind: &str| {
            let quote: Quote = serde_json::from_value(serde_json::json!({
                "id": 7, "listing": 1, "buyer": buyer, "seller": seller,
                "catalog": {"ruleset": "tacsim", "code": "metals"}, "market": "ceres",
                "price": 10, "quantity": 2, "activated": true,
                "observed": {"definition_version": 1, "listing": 1, "artefact": null},
                "expires": {"clock": "RealUtc", "at": 10_000}, "contract": 3,
                "lot": {"kind": kind, "source": 11, "destination": 12, "commodity": "metals",
                        "grade": 0, "accepted_at": 100, "draw_by": 3_100,
                        "marker": (kind == "deliver").then_some("ab")},
                "revision": 2,
            }))
            .expect("a quote loads");
            quote_actor(&quote)
        };
        for kind in ["draw", "hold"] {
            assert_eq!(player(&own, &organization, kind), Some(ObjId(7)), "{kind}");
            assert_eq!(player(&own, &person, kind), None, "{kind}");
        }
        assert_eq!(player(&organization, &own, "deliver"), Some(ObjId(7)));
        assert_eq!(player(&person, &own, "deliver"), None);
    }

    /// A run wants no more once one hold has had it all, also when a part of that is sold already. Goods in
    /// a locker do not count.
    #[test]
    fn a_run_wants_goods_until_one_hold_has_them_all() {
        let mut watch = trade_watch();
        if let Objective::Trade { quantity, .. } = &mut watch.objective {
            *quantity = 60;
        }
        let in_hold = |hold: u64, lot: TradeReceipt| TradeReceipt { hold, ..lot };
        watch.remember_trade_lot(in_hold(3, lot(1, true, "stickney", 40, 20)));
        watch.remember_trade_lot(in_hold(9, lot(2, true, "stickney", 60, 21)));
        assert!(watch.bought_enough(|_| true));
        assert!(!watch.bought_enough(|lot| lot.hold != 9), "9 is a locker");
        watch.remember_trade_lot(in_hold(3, lot(3, false, "ceres", 40, 30)));
        watch.remember_trade_lot(in_hold(3, lot(4, true, "stickney", 20, 40)));
        assert!(watch.bought_enough(|lot| lot.hold != 9));
    }

    fn lot(id: u64, purchase: bool, market: &str, quantity: u64, at: i64) -> TradeReceipt {
        TradeReceipt {
            quote: id,
            contract: id,
            transaction: id,
            market: market.into(),
            quantity,
            accepted_at: at,
            settled_at: at + 1,
            ..trade(purchase)
        }
    }

    #[test]
    fn of_too_many_lots_the_smallest_gives_way() {
        let mut watch = trade_watch();
        for id in 0..40 {
            watch.remember_trade_lot(lot(id, true, "stickney", id + 1, 20));
        }
        assert_eq!(watch.candidates.len(), MAX_CUMULATIVE_RECEIPTS);
        assert!(watch.candidates.iter().all(|r| r.quantity > 8));
        assert!(!watch.remember_trade_lot(lot(0, true, "stickney", 1, 20)));
        let book = TradeBook {
            schema: 1,
            actor: ObjId(7),
            watches: vec![watch],
        };
        assert!(book.check().is_ok());
    }

    /// **A trade adds up**: any purchases at the origin, any later sales at the destination, of one hold.
    /// Each unit sold was bought and paid before, and counts once.
    #[test]
    fn a_trade_adds_up_only_what_was_bought_before_it_was_sold() {
        let buy = |id, quantity, at| lot(id, true, "stickney", quantity, at);
        let sell = |id, quantity, at| lot(id, false, "ceres", quantity, at);
        let finished = |lots: &[TradeReceipt]| {
            let mut watch = trade_watch();
            if let Objective::Trade { quantity, .. } = &mut watch.objective {
                *quantity = 60;
            }
            for lot in lots {
                watch.remember_trade_lot(lot.clone());
            }
            let done = watch.finish_trade(|_| true);
            let book = TradeBook {
                schema: 1,
                actor: ObjId(7),
                watches: vec![watch.clone()],
            };
            book.check().unwrap();
            if done {
                let proof = ObjectiveProof::Trade {
                    purchase: watch.purchase.clone().unwrap(),
                    extra_purchases: watch.extra_purchases.clone(),
                    sale: watch.sale.clone().unwrap(),
                    extra_sales: watch.extra_sales.clone(),
                };
                let at = |at| Stamp {
                    at_ic: at,
                    at_utc: at,
                };
                let valid = |accepted, checked| {
                    let (from, to) = (at(accepted), at(checked));
                    proof.check_for(&watch.objective, ObjId(7), &from, &to)
                };
                assert!(valid(20, 90).is_ok());
                assert!(valid(21, 90).is_err(), "a lot from before the quest");
                assert!(valid(20, 45).is_err(), "a sale after the check");
            }
            done
        };
        let (first, second) = (buy(1, 35, 20), buy(2, 25, 30));
        let pair = [first.clone(), second.clone()];
        assert!(finished(&[&pair[..], &[sell(3, 60, 50)]].concat()));
        assert!(finished(
            &[&pair[..], &[sell(3, 40, 50), sell(4, 20, 60)]].concat()
        ));
        // Two trips count too.
        assert!(finished(&[
            first.clone(),
            sell(3, 35, 25),
            second.clone(),
            sell(4, 25, 50)
        ]));

        for (why, sales) in [
            ("too little sold", vec![sell(3, 40, 50)]),
            ("sold before enough was bought", vec![sell(3, 60, 25)]),
            (
                "one sale counted twice",
                vec![sell(3, 30, 50), sell(3, 30, 50)],
            ),
            (
                "sold from another ship",
                vec![TradeReceipt {
                    hold: 4,
                    ..sell(3, 60, 50)
                }],
            ),
            (
                "sold back at the origin",
                vec![lot(3, false, "stickney", 60, 50)],
            ),
            (
                "other goods after a sale back at the origin",
                vec![lot(3, false, "stickney", 10, 40), sell(4, 60, 50)],
            ),
        ] {
            assert!(!finished(&[&pair[..], &sales].concat()), "{why}");
        }
        let other_ship = TradeReceipt { hold: 4, ..second };
        assert!(
            !finished(&[first.clone(), other_ship, sell(3, 60, 50)]),
            "bought into two ships"
        );
        assert!(!finished(&[first.clone(), first, sell(3, 60, 50)]));
    }

    /// **A stored pair of the older rule goes on**: the delivery refused the 35 t that the step to buy
    /// kept. The rest is bought and all of it sold, in one sale or in two.
    #[test]
    fn a_stored_trade_that_refused_a_small_purchase_can_be_finished() {
        let accepted = serde_json::json!({"at_utc": 1_000, "at_ic": 5_000});
        let key = serde_json::json!({
            "source": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
            "booking": null,
            "actor": 7
        });
        let receipt = |id: u64, purchase: bool, quantity: u64, at: i64| {
            serde_json::json!({
                "actor": 7, "quote": id, "contract": id, "transaction": id,
                "market": if purchase { "ceres" } else { "stickney" },
                "commodity": "metals", "quantity": quantity, "hold": 3, "purchase": purchase,
                "accepted_at": at, "settled_at": at + 5
            })
        };
        let saved = serde_json::json!({
            "schema": 1,
            "actor": 7,
            "watches": [
                {
                    "key": key, "checkpoint": "buy_metals", "accepted": accepted,
                    "objective": {
                        "kind": "market_purchase", "market": "ceres", "commodity": "metals",
                        "quantity": 60
                    },
                    "candidates": [receipt(11, true, 35, 1_100)], "purchase": null, "sale": null
                },
                {
                    "key": key, "checkpoint": "deliver_metals", "accepted": accepted,
                    "objective": {
                        "kind": "trade", "origin": "ceres", "destination": "stickney",
                        "commodity": "metals", "quantity": 60
                    },
                    "candidates": [], "purchase": null, "sale": null
                }
            ]
        });
        let apply = |book: &mut TradeBook, lot: Value| {
            let lot: TradeReceipt = serde_json::from_value(lot).unwrap();
            assert!(apply_receipt_in_place(book, &lot));
            for watch in &mut book.watches {
                watch.finish_trade(|_| true);
            }
        };
        assert!(TradeBook::read(&saved, ObjId(8)).is_none());
        for sales in [&[60][..], &[40, 20]] {
            let mut book = TradeBook::read(&saved, ObjId(7)).expect("still readable");
            assert!(!book.watches[0].is_satisfied());
            apply(&mut book, receipt(12, true, 25, 1_200));
            assert!(book.watches[0].is_satisfied(), "60 t are bought");
            assert!(!book.watches[1].is_satisfied(), "and none sold");
            for (id, quantity) in (13..).zip(sales) {
                apply(&mut book, receipt(id, false, *quantity, 1_300));
            }
            assert!(book.watches[1].is_satisfied(), "sold as {sales:?}");
            let kept = serde_json::to_value(&book).unwrap();
            assert_eq!(TradeBook::read(&kept, ObjId(7)), Some(book));
        }
        // Whoever took the money back takes the lot back, and the rest stays.
        let mut book = TradeBook::read(&saved, ObjId(7)).unwrap();
        apply(&mut book, receipt(12, true, 25, 1_200));
        apply(&mut book, receipt(13, false, 60, 1_300));
        let delivery = &mut book.watches[1];
        assert!(!delivery.drop_reversed(&BTreeSet::from([99])));
        assert!(delivery.drop_reversed(&BTreeSet::from([12])));
        assert!(!delivery.is_satisfied() && !delivery.finish_trade(|_| true));
        assert_eq!((delivery.candidates.len(), delivery.sales.len()), (1, 1));
    }

    #[test]
    fn survey_receipts_bind_actor_fresh_start_and_success_time() {
        let objective = Objective::Survey {
            mode: "scan".into(),
        };
        let accepted = Stamp {
            at_utc: 10,
            at_ic: 100,
        };
        let checked = Stamp {
            at_utc: 20,
            at_ic: 110,
        };
        let mut receipt = survey("scan");
        let proof = ObjectiveProof::Survey {
            receipt: receipt.clone(),
        };
        assert!(
            proof
                .check_for(&objective, ObjId(7), &accepted, &checked)
                .is_ok()
        );
        assert!(
            proof
                .check_for(&objective, ObjId(9), &accepted, &checked)
                .is_err()
        );
        receipt.started_ic = accepted.at_ic;
        assert!(
            ObjectiveProof::Survey { receipt }
                .check_for(&objective, ObjId(7), &accepted, &checked)
                .is_err()
        );
        assert!(
            proof
                .check_for(
                    &objective,
                    ObjId(7),
                    &accepted,
                    &Stamp {
                        at_utc: 19,
                        at_ic: 109
                    }
                )
                .is_err()
        );
    }

    #[test]
    fn survey_book_keeps_both_modes_and_rejects_changed_or_foreign_receipt() {
        let scan = survey("scan");
        let sound = survey("sound");
        let book = SurveyEvidenceBook {
            schema: 1,
            actor: ObjId(7),
            scan: Some(scan.clone()),
            sound: Some(sound.clone()),
            mined: Vec::new(),
        };
        assert!(book.check().is_ok());
        assert!(proof_current(
            Some(&book),
            ObjId(7),
            &ObjectiveProof::Survey {
                receipt: scan.clone()
            }
        ));
        assert!(proof_current(
            Some(&book),
            ObjId(7),
            &ObjectiveProof::Survey { receipt: sound }
        ));
        assert!(!proof_current(
            Some(&book),
            ObjId(9),
            &ObjectiveProof::Survey {
                receipt: scan.clone()
            }
        ));
        let mut changed = scan;
        changed.ordinal += 1;
        assert!(!proof_current(
            Some(&book),
            ObjId(7),
            &ObjectiveProof::Survey { receipt: changed }
        ));
        assert!(!proof_current(
            None,
            ObjId(7),
            &ObjectiveProof::Survey {
                receipt: survey("scan")
            }
        ));
    }

    #[test]
    fn trade_pair_requires_same_actor_hold_route_and_forward_paid_order() {
        let purchase = trade(true);
        let sale = trade(false);
        let proof = ObjectiveProof::Trade {
            purchase: purchase.clone(),
            extra_purchases: Vec::new(),
            sale: sale.clone(),
            extra_sales: Vec::new(),
        };
        // An old proof has the two receipts alone.
        assert_eq!(
            serde_json::to_value(&proof).unwrap(),
            serde_json::json!({"kind": "trade", "purchase": purchase, "sale": sale})
        );
        // Contract, transaction and vault zero are legitimate owner identities.
        assert!(
            proof
                .check_for(
                    &objective(),
                    ObjId(7),
                    &Stamp {
                        at_utc: 10,
                        at_ic: 10
                    },
                    &Stamp {
                        at_utc: 25,
                        at_ic: 25
                    }
                )
                .is_ok()
        );
        for wrong in [
            TradeReceipt {
                actor: ObjId(9),
                ..sale.clone()
            },
            TradeReceipt {
                hold: 4,
                ..sale.clone()
            },
            TradeReceipt {
                market: "stickney".into(),
                ..sale.clone()
            },
            TradeReceipt {
                commodity: "water".into(),
                ..sale.clone()
            },
            TradeReceipt {
                accepted_at: 14,
                ..sale.clone()
            },
        ] {
            assert!(
                ObjectiveProof::Trade {
                    purchase: purchase.clone(),
                    extra_purchases: Vec::new(),
                    sale: wrong,
                    extra_sales: Vec::new(),
                }
                .check(&objective())
                .is_err()
            );
        }
        assert!(
            proof
                .check_for(
                    &objective(),
                    ObjId(7),
                    &Stamp {
                        at_utc: 11,
                        at_ic: 10
                    },
                    &Stamp {
                        at_utc: 25,
                        at_ic: 25
                    }
                )
                .is_err()
        );
    }

    #[test]
    fn p2_tsw_42_in_place_receipt_matching_is_idempotent_and_reports_changes() {
        let actor = ObjId(7);
        let objective = Objective::Trade {
            origin: "stickney".into(),
            destination: "ceres".into(),
            commodity: "industrial_parts".into(),
            quantity: 2,
        };
        let mut book = TradeBook {
            schema: 1,
            actor,
            watches: vec![TradeWatch {
                key: QuestKey {
                    source: "tacsim.quests.first_steps/quest.dov_fittings".into(),
                    booking: None,
                    actor: Some(actor),
                },
                checkpoint: "deliver".into(),
                accepted: Stamp {
                    at_ic: 10,
                    at_utc: 10,
                },
                objective,
                candidates: Vec::new(),
                sales: Vec::new(),
                purchase: None,
                extra_purchases: Vec::new(),
                sale: None,
                extra_sales: Vec::new(),
            }],
        };
        let purchase = TradeReceipt {
            actor,
            quote: 1,
            contract: 11,
            transaction: 101,
            market: "stickney".into(),
            commodity: "industrial_parts".into(),
            quantity: 2,
            hold: 3,
            purchase: true,
            accepted_at: 12,
            settled_at: 13,
        };
        let sale = TradeReceipt {
            actor,
            quote: 2,
            contract: 12,
            transaction: 102,
            market: "ceres".into(),
            commodity: "industrial_parts".into(),
            quantity: 2,
            hold: 3,
            purchase: false,
            accepted_at: 15,
            settled_at: 16,
        };
        assert!(apply_receipt_in_place(&mut book, &purchase));
        assert!(
            !apply_receipt_in_place(&mut book, &purchase),
            "reapplying identical purchase must be a no-op"
        );
        assert!(apply_receipt_in_place(&mut book, &sale));
        assert!(book.watches[0].finish_trade(|_| true));
        assert!(book.watches[0].sale.is_some());
        assert!(
            !apply_receipt_in_place(&mut book, &sale),
            "reapplying sale after watch matched must be a no-op"
        );
    }

    #[test]
    fn p2_tsw_42_prune_removes_inactive_watches_and_deletes_empty_trade_books() {
        let actor_done = ObjId(7);
        let actor_active = ObjId(8);
        let key_done = QuestKey {
            source: "tacsim.quests.first_steps/quest.dov_fittings".into(),
            booking: None,
            actor: Some(actor_done),
        };
        let key_active = QuestKey {
            source: "tacsim.quests.first_steps/quest.dov_fittings".into(),
            booking: None,
            actor: Some(actor_active),
        };
        let make_watch = |key: QuestKey| TradeWatch {
            key,
            checkpoint: "deliver".into(),
            accepted: Stamp {
                at_ic: 10,
                at_utc: 10,
            },
            objective: Objective::Trade {
                origin: "stickney".into(),
                destination: "ceres".into(),
                commodity: "industrial_parts".into(),
                quantity: 2,
            },
            candidates: Vec::new(),
            sales: Vec::new(),
            purchase: None,
            extra_purchases: Vec::new(),
            sale: None,
            extra_sales: Vec::new(),
        };
        let mut store = TradeEvidenceStore::default();
        store.books.insert(
            actor_done,
            TradeBook {
                schema: 1,
                actor: actor_done,
                watches: vec![make_watch(key_done)],
            },
        );
        store.books.insert(
            actor_active,
            TradeBook {
                schema: 1,
                actor: actor_active,
                watches: vec![make_watch(key_active)],
            },
        );

        let refreshed = BTreeSet::from([actor_done]);
        let actions = store.prune_in_place(&[], &refreshed);
        assert!(
            !store.books.contains_key(&actor_done),
            "refreshed actor with no active trade quests must have empty book removed"
        );
        assert!(
            store.books.contains_key(&actor_active),
            "un-refreshed other actor's book remains untouched"
        );
        assert_eq!(actions.len(), 1);
        assert!(matches!(actions[0], PruneAction::Delete(id) if id == actor_done));
    }

    #[test]
    fn cumulative_market_purchase_lots_satisfy_objective_and_reject_duplicates() {
        let actor = ObjId(77);
        let accepted = Stamp {
            at_ic: 100,
            at_utc: 100,
        };
        let checked = Stamp {
            at_ic: 200,
            at_utc: 200,
        };
        let objective = Objective::MarketPurchase {
            market: "ceres".into(),
            commodity: "propellant".into(),
            quantity: 70,
        };
        let make_lot = |id: u64, qty: u64| TradeReceipt {
            actor,
            quote: id,
            contract: id,
            transaction: id,
            market: "ceres".into(),
            commodity: "propellant".into(),
            quantity: qty,
            hold: 10,
            purchase: true,
            accepted_at: 110 + id as i64,
            settled_at: 115 + id as i64,
        };

        // Buying 7 lots of 10t propellant satisfies the 70t cumulative requirement
        let lots: Vec<TradeReceipt> = (1..=7).map(|i| make_lot(i, 10)).collect();
        let proof = ObjectiveProof::MarketPurchase {
            purchase: lots[0].clone(),
            extra_purchases: lots[1..].to_vec(),
        };
        assert!(
            proof
                .check_for(&objective, actor, &accepted, &checked)
                .is_ok()
        );

        // 6 lots (60t < 70t) must fail
        let short_proof = ObjectiveProof::MarketPurchase {
            purchase: lots[0].clone(),
            extra_purchases: lots[1..6].to_vec(),
        };
        assert!(
            short_proof
                .check_for(&objective, actor, &accepted, &checked)
                .is_err()
        );

        // Duplicate contract/tx IDs must never double-count toward the target
        let dup_proof = ObjectiveProof::MarketPurchase {
            purchase: make_lot(1, 40),
            extra_purchases: vec![make_lot(1, 40)],
        };
        assert!(
            dup_proof
                .check_for(&objective, actor, &accepted, &checked)
                .is_err()
        );

        // TradeWatch accumulates partial lots cleanly until satisfied
        let mut watch = TradeWatch {
            key: QuestKey {
                source: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel".into(),
                booking: None,
                actor: Some(actor),
            },
            checkpoint: "buy_propellant".into(),
            accepted: accepted.clone(),
            objective: objective.clone(),
            candidates: Vec::new(),
            sales: Vec::new(),
            purchase: None,
            extra_purchases: Vec::new(),
            sale: None,
            extra_sales: Vec::new(),
        };
        for lot in &lots[..6] {
            assert!(watch.remember_market_lot(lot.clone()));
            assert!(!watch.is_satisfied());
        }
        assert!(watch.remember_market_lot(lots[6].clone()));
        assert!(watch.is_satisfied());
        let book = TradeBook {
            schema: 1,
            actor,
            watches: vec![watch],
        };
        assert!(book.check().is_ok());

        // Legacy serialized single-lot JSON without extra_purchases still deserializes cleanly
        let legacy_json = serde_json::json!({
            "kind": "market_purchase",
            "purchase": make_lot(10, 70)
        });
        let decoded: ObjectiveProof = serde_json::from_value(legacy_json).unwrap();
        assert!(
            decoded
                .check_for(&objective, actor, &accepted, &checked)
                .is_ok()
        );
    }
}
