//! R9a: finite lunar fabrication, conserved output conversion and physical deployment.
use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionProvider, ActionTxn,
    AuthoritativeActionOutput, CanonicalId, Ctx, DefinitionRef, ObjId, PerceivedRef,
    ProjectedParameter, ProjectedParameterKind, ProjectedParameterSchema, ProjectedTargetSchema,
    ProviderOfferDraft, RevisionSet, RulesValue, StateFamilyHandle, SubjectKey, World,
};
use mush_economy::{EconomyStore, VaultId};
use mush_inventory::record::Lineage;
use mush_inventory::{EndpointRef, InventoryFamilies, LotId};
use mush_org::{OrgId, PrincipalId};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeMap;

use crate::port_tick::Reads;

pub const ACTION: &str = "tacsim_relay_fabricate";
pub const OUTCOME: &str = "tacsim_relay_fabricate_result";
pub const FAMILY: &str = "tacsim.relay_fabrications";
pub const KEY: &str = "tacsim:relay_foundry";
pub const CARGO_BEHAVIOR: &str = "tacsim.relay_cargo";
pub const PACK: &str = "tacsim.relay.manufacture";
/// **The manufacture pack's shipped version** (doc 48 unit PL.2b: v2 adds [`BLANK_RECIPE`]);
/// a pair or blank order pins it.
pub const PACK_VERSION: u32 = 2;
pub const RECIPE: &str = "private_pair";
/// **The blank's recipe** (doc 48 unit PL.2b), at the foundry beside [`RECIPE`]: each blank
/// one lot, received into the blank pool by `+relaypair/receive`.
pub const BLANK_RECIPE: &str = "relay_blank";
pub const KNOWHOW: &str = "relay.entanglement";
pub const BLANK: &str = "relay_blank";
pub const OUTPUT: &str = "relay_pair";
/// **The staff's one blank issue** (`+relaypair/stock`), the foundry's starting stock.
pub const STOCK_BLANKS: u64 = 8;
/// **The most pairs one foundry's book may ever hold** (doc 48 unit PL.2b): every pair takes two
/// of the relay registry's nodes. The live bound is [`installable`]; this one bounds the
/// documents, which carry no registry.
pub const MAX_PAIRS: usize = mush_sim::relay::MAX_NODES / 2;
pub const HALF_KG: u64 = 5_000;
/// The stock's or the receive's refusal past the registry's room: `{limit}`, `{issued}`.
pub const BLANKS_PAST_LIMIT: &str = "The relay registry can host {limit} private pairs, and the \
     foundry has issued {issued} blanks for them; it takes no more.";
/// The refusal of a second stock.
const STOCK_ISSUED: &str = "The finite foundry stock was already issued.";
/// The refusal of a stock while the foundry's book does not read. What is wrong goes to the log alone.
const BOOK_UNREADABLE: &str = "The foundry's book cannot be read right now.";
/// The refusal of a collection. A pair of somebody else's gets the same as an order that has none.
const NOT_COLLECTED: &str = "Output owner must collect a claimed pair at the lunar foundry.";
/// The refusal of a second claim on one order.
const CLAIMED: &str = "That pair is claimed already. Its owner collects it at the lunar foundry.";
/// The refusal of an installation. A half of somebody else's gets the same as a number that is none.
const NOT_INSTALLED: &str =
    "Local cargo title, owned empty mount and operator authority are required.";
/// The refusal of a refit. A pair of somebody else's gets the same as an order that has none.
const NOT_FITTED: &str = "Refit needs both titled, usable halves on the Lunar dock, an idle \
     cruiser and Fleet authority";
const NO_CAPACITY: &str = "No independent relay installation capacity";
/// The refusal of a discovery, whatever is missing: whether there is such a half, whether it stands here, and
/// whether its pair is complete.
const NOT_DISCOVERED: &str = "Inspect an installed private relay in person.";
/// The claim's refusal past the registry's room: `{limit}`, `{fabricated}`.
pub const PAIRS_PAST_LIMIT: &str = "The relay registry can host {limit} private pairs, and the \
     foundry has fabricated {fabricated}; it fabricates no more.";

/// Exact inventory output consumed once. This is the provenance of two machines,
/// never a second writable quantity balance.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Receipt {
    pub order: u64,
    pub lot: LotId,
    pub owner: PrincipalId,
    pub actor: ObjId,
}
/// One bounded world book, keyed by the actual foundry object.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Fabrications {
    pub facility: ObjId,
    pub stocked: bool,
    pub receipts: BTreeMap<u64, Receipt>,
    /// **The blanks received from the foundry's own `relay_blank` orders** (doc 48 unit PL.2b),
    /// keyed by the produced lot each consumed into the blank pool: their receipts, as
    /// [`Self::receipts`] are the pairs'. Skipped when empty.
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    pub blanks: BTreeMap<u64, BlankReceipt>,
}
/// **One produced lot of blanks received** (doc 48 unit PL.2b): the order that made it, the lot
/// it consumed, and the blanks it credited to the pool.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct BlankReceipt {
    pub order: u64,
    pub lot: LotId,
    pub qty: u64,
    pub owner: PrincipalId,
    pub actor: ObjId,
}
impl Fabrications {
    /// **The blanks the foundry has issued**: the staff's stock, if issued, and every blank
    /// received. Each is a pair to come, so it never passes [`installable`].
    #[must_use]
    pub fn issued(&self) -> u64 {
        let stock = if self.stocked { STOCK_BLANKS } else { 0 };
        self.blanks
            .values()
            .fold(stock, |sum, receipt| sum.saturating_add(receipt.qty))
    }

    pub fn check(&self) -> Result<(), String> {
        if self.facility.0 == 0
            || self.issued() > MAX_PAIRS as u64
            || self
                .receipts
                .iter()
                .any(|(key, r)| *key == 0 || *key != r.order)
            || self
                .blanks
                .iter()
                .any(|(key, r)| *key == 0 || *key != r.lot.0 || r.order == 0 || r.qty == 0)
            || self.receipts.len() as u64 > self.issued()
        {
            return Err("invalid relay fabrication census".into());
        }
        let lots: std::collections::BTreeSet<_> = self
            .receipts
            .values()
            .map(|r| r.lot)
            .chain(self.blanks.values().map(|r| r.lot))
            .collect();
        if lots.len() != self.receipts.len() + self.blanks.len() {
            return Err("duplicate fabricated lot".into());
        }
        Ok(())
    }
}

/// **The private pairs the relay registry can hold for `f`** (doc 48 unit PL.2b; the owner's
/// ruling on PL.2b): its pairs installed now, and as many more as the registry's free nodes (two
/// a pair) and free pairs allow (`mush_sim::relay::MAX_NODES`, `mush_sim::relay::MAX_PAIRS`),
/// never past [`MAX_PAIRS`]. The blanks the foundry issues never pass it, nor the pairs it
/// fabricates. With the public star's five nodes and nothing private installed it reads 13.
#[must_use]
pub fn installable(w: &World, f: &Foundry) -> usize {
    let Some(registry) = mush_propagation::routing::registry(w) else {
        return 0;
    };
    let installed = f
        .machines
        .values()
        .filter(|m| m.installed.iter().all(Option::is_some))
        .count();
    let free_nodes = mush_sim::relay::MAX_NODES.saturating_sub(registry.nodes.len());
    let free_pairs = mush_sim::relay::MAX_PAIRS.saturating_sub(registry.pairs.len());
    installed
        .saturating_add((free_nodes / 2).min(free_pairs))
        .min(MAX_PAIRS)
}
/// Physical identities are recorded with their creation/title post-images.
#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Machines {
    pub halves: [ObjId; 2],
    pub titled: [bool; 2],
    pub installed: [Option<ObjId>; 2],
    /// A removed Fleet pair retains its original cradles for checked remounting.
    #[serde(default)]
    pub dismounted: Option<[ObjId; 2]>,
    pub operator: Option<OrgId>,
    pub discovery: Option<u64>,
}
#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Foundry {
    pub facility: ObjId,
    pub place: ObjId,
    pub vault: VaultId,
    pub owner: OrgId,
    pub machines: BTreeMap<u64, Machines>,
}
impl Foundry {
    pub fn check(&self) -> Result<(), String> {
        if self.facility.0 == 0 || self.place.0 == 0 || self.machines.len() > MAX_PAIRS {
            return Err("invalid relay foundry".into());
        }
        let ids: std::collections::BTreeSet<_> =
            self.machines.values().flat_map(|m| m.halves).collect();
        if ids.len() != self.machines.len() * 2 || ids.contains(&ObjId(0)) {
            return Err("duplicate relay cargo identity".into());
        }
        let nodes: Vec<_> = self
            .machines
            .values()
            .flat_map(|m| {
                m.installed
                    .into_iter()
                    .flatten()
                    .chain(m.dismounted.into_iter().flatten())
            })
            .collect();
        if nodes
            .iter()
            .collect::<std::collections::BTreeSet<_>>()
            .len()
            != nodes.len()
            || nodes.iter().any(|n| ids.contains(n))
            || self.machines.values().any(|m| {
                m.installed.iter().any(Option::is_some) != m.operator.is_some()
                    || m.installed
                        .iter()
                        .enumerate()
                        .any(|(i, n)| n.is_some() && !m.titled[i])
                    || m.dismounted.is_some() && m.installed.iter().any(Option::is_some)
                    || m.discovery.is_some()
                        && m.dismounted.is_none()
                        && m.installed.iter().any(Option::is_none)
            })
        {
            return Err("Invalid relay installation census".into());
        }
        Ok(())
    }
}
/// A command-created offer proposal, checked again by projection. RAM only;
/// losing it loses an offer, never inputs or a completed fabrication.
#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct Proposal {
    pub actor: ObjId,
    pub facility: ObjId,
    pub vault: VaultId,
    pub order: u64,
    pub lot: LotId,
    pub owner: PrincipalId,
    /// **The recipe the order ran** (doc 48 unit PL.2b): [`RECIPE`] for a claim,
    /// [`BLANK_RECIPE`] for a receive.
    pub recipe: String,
}

/// The good a foundry recipe makes: a pair's [`OUTPUT`], a blank's [`BLANK`].
fn output_of(recipe: &str) -> Option<&'static str> {
    match recipe {
        RECIPE => Some(OUTPUT),
        BLANK_RECIPE => Some(BLANK),
        _ => None,
    }
}
pub fn current(w: &World) -> Option<&Foundry> {
    w.module_state::<crate::TacsimStore>()?
        .relay_foundry
        .as_ref()
}
fn err(code: ActionErrorCode, message: &'static str) -> ActionError {
    crate::port_tick::port_error(code, message)
}
fn invalid() -> ActionError {
    err(
        ActionErrorCode::InvalidRequest,
        "No usable relay fabrication offer.",
    )
}
fn ready(w: &World, f: &Foundry) -> bool {
    w.get(f.facility).is_some_and(|o| {
        o.kind == mush_core::ObjKind::Thing
            && !o.flags.contains(mush_core::Flags::GOING)
            && o.location == Some(f.place)
    }) && w
        .module_state::<mush_industry::IndustryStore>()
        .and_then(|s| s.facility(f.facility))
        .is_some_and(|r| {
            r.owner() == &PrincipalId::Organization(f.owner)
                && r.capabilities().iter().any(|c| c.as_str() == KNOWHOW)
        })
        && w.module_state::<EconomyStore>()
            .and_then(|s| s.snapshot().vault(f.vault))
            .is_some_and(|v| {
                v.owner == PrincipalId::Organization(f.owner)
                    && v.backing == mush_economy::CustodyRef::Container(f.facility)
                    && v.status == mush_economy::VaultStatus::Active
            })
}
/// The foundry while it works: what every command there asks first.
pub(crate) fn working(w: &World) -> Result<&Foundry, String> {
    let f = current(w).ok_or("The lunar relay foundry is unavailable")?;
    if !ready(w, f) {
        return Err("The lunar relay foundry needs repair".into());
    }
    Ok(f)
}
/// An official of the foundry, who stands there.
pub(crate) fn authorized(w: &World, actor: ObjId, f: &Foundry) -> bool {
    ready(w, f)
        && w.get(actor).is_some_and(|o| o.location == Some(f.place))
        && mush_economy::acts_for(w, actor, &PrincipalId::Organization(f.owner))
        && mush_economy::may_take_from_vault(w, actor, f.vault)
        && w.module_state::<mush_industry::IndustryStore>()
            .and_then(|s| s.facility(f.facility))
            .is_some_and(|r| r.owner() == &PrincipalId::Organization(f.owner))
}
fn save(ctx: &mut Ctx<'_>, f: Foundry) -> Result<(), String> {
    f.check()?;
    let value = serde_json::to_value(&f).map_err(|e| e.to_string())?;
    let before = ctx
        .w
        .module_state_mut::<crate::TacsimStore>()
        .ok_or("TacSim missing")?
        .relay_foundry
        .replace(f);
    crate::port_network_feed::relay_foundry::machines_changed(ctx, before.as_ref());
    crate::store::push_op(
        ctx.out,
        mush_core::ModuleWrite::JsonSet {
            key: KEY.into(),
            value,
        },
    );
    ctx.out.pin_deferred();
    Ok(())
}
fn paid(w: &World, wo: &mush_industry::WorkOrder) -> bool {
    mush_industry::money::live_hold_in(w, wo.id()).is_none()
        && w.module_state::<EconomyStore>().is_some_and(|s| s.snapshot().holds().any(|h|
            h.purpose == mush_industry::money::purpose(wo.id())
                && h.account == wo.budget_account()
                && matches!(h.status, mush_economy::HoldStatus::Consumed { amount, .. } if amount == mush_industry::money::order_price(w, wo))))
}
fn proposal_current(e: &mush_core::Engine, p: &Proposal) -> bool {
    let Some(h) = e.world.module_state::<mush_industry::IndustryHandles>() else {
        return false;
    };
    let Ok(Some(wo)) = e
        .action_state()
        .get(&h.0.work_orders, &mush_industry::WorkOrderId(p.order))
    else {
        return false;
    };
    let Some(output) = output_of(&p.recipe) else {
        return false;
    };
    paid(&e.world, wo)
        && matches!(wo.state(), mush_industry::WorkOrderState::Completed { .. })
        && wo.facility() == p.facility
        && wo.recipe().pack().as_str() == PACK
        && wo.recipe().id().as_str() == p.recipe
        && wo.recipe().version() == PACK_VERSION
        // A pair's order makes one pair; a blank order makes one lot a blank.
        && (p.recipe == BLANK_RECIPE || wo.quantity() == 1)
        && wo.destination().endpoint() == EndpointRef(p.vault)
        && wo.beneficiary() == &p.owner
        && !e
            .world
            .module_state::<mush_market::MarketStore>()
            .is_some_and(|s| {
                id(output)
                    .ok()
                    .is_some_and(|good| s.lot_listing_of(EndpointRef(p.vault), &good).is_some())
            })
}
pub struct Provider {
    pub action: DefinitionRef,
    pub outcome: DefinitionRef,
    pub inventory: InventoryFamilies,
    pub book: StateFamilyHandle<ObjId, Fabrications>,
}
impl ActionProvider for Provider {
    fn validate_invocation(&self, i: &ActionInvocation) -> Result<(), ActionError> {
        if i.subject() != &PerceivedRef::SelfActor
            || !i.targets().is_empty()
            || !matches!(
                i.parameters().get("op").and_then(Value::as_str),
                Some("stock" | "claim" | "receive")
            )
        {
            return Err(invalid());
        }
        Ok(())
    }
    fn project_offer(
        &self,
        action: &DefinitionRef,
        q: &mush_core::LegalActionQuery,
        e: &mush_core::Engine,
    ) -> Result<Option<ProviderOfferDraft>, ActionError> {
        if action != &self.action
            || q.truth_subject() != &(SubjectKey::Object { id: q.actor() })
            || q.projected_subject() != &PerceivedRef::SelfActor
        {
            return Ok(None);
        }
        let Some(f) = current(&e.world).filter(|f| authorized(&e.world, q.actor(), f)) else {
            return Ok(None);
        };
        let proposal = e
            .world
            .module_state::<crate::TacsimStore>()
            .and_then(|s| s.relay_proposals.get(&q.actor()))
            .filter(|p| {
                p.facility == f.facility
                    && p.vault == f.vault
                    && mush_economy::acts_for(&e.world, q.actor(), &p.owner)
                    && proposal_current(e, p)
            })
            .cloned();
        let mut guards = e
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| invalid())?;
        guards
            .add_definition(
                action.clone(),
                e.registry.definitions().ok_or_else(invalid)?,
            )
            .map_err(|_| invalid())?;
        Ok(Some(ProviderOfferDraft {
            fixed_parameters: json!({"facility":f.facility,"vault":f.vault,"proposal":proposal,"limit":installable(&e.world, f)}),
            parameters: ProjectedParameterSchema::new(vec![ProjectedParameter {
                id: CanonicalId::new("op").map_err(|_| invalid())?,
                required: true,
                kind: ProjectedParameterKind::Choice {
                    choices: vec!["stock".into(), "claim".into(), "receive".into()],
                },
            }])
            .map_err(|_| invalid())?,
            targets: ProjectedTargetSchema::None,
            required_channels: vec![],
            expires: None,
            presentation: mush_core::ActionPresentation::new(
                "relay-fabricate",
                "Fabricate relay machinery",
                "Issue finite foundry inputs or consume completed industrial output.",
            )
            .map_err(|_| invalid())?,
            guards: guards.finish().map_err(|_| invalid())?,
        }))
    }
    fn prepare_authoritative(
        &self,
        i: &ActionInvocation,
        t: &mut ActionTxn<'_>,
    ) -> Result<AuthoritativeActionOutput, ActionError> {
        self.validate_invocation(i)?;
        let p = i.parameters();
        let facility: ObjId =
            serde_json::from_value(p["facility"].clone()).map_err(|_| invalid())?;
        let vault: VaultId = serde_json::from_value(p["vault"].clone()).map_err(|_| invalid())?;
        let before = t
            .get(&self.book, &facility)
            .map_err(|_| invalid())?
            .cloned();
        let mut book = before.clone().unwrap_or(Fabrications {
            facility,
            stocked: false,
            receipts: BTreeMap::new(),
            blanks: BTreeMap::new(),
        });
        if book.facility != facility {
            return Err(invalid());
        }
        // Doc 48 unit PL.2b: the registry's room, projected with the offer (the world is not the
        // transaction's); every blank issued and every pair fabricated stays within it.
        let limit = p["limit"]
            .as_u64()
            .ok_or_else(invalid)?
            .min(MAX_PAIRS as u64);
        let past = || {
            err(
                ActionErrorCode::BoundsExceeded,
                "The relay registry has no room for another private pair.",
            )
        };
        let blank = CanonicalId::new(BLANK).map_err(|_| invalid())?;
        let mut order = 0;
        if p["op"] == "stock" {
            if book.stocked {
                return Err(err(ActionErrorCode::Conflict, STOCK_ISSUED));
            }
            if book.issued().saturating_add(STOCK_BLANKS) > limit {
                return Err(past());
            }
            let pool =
                mush_inventory::pool_key(EndpointRef(vault), &blank).map_err(|_| invalid())?;
            // A blank pool before the stock is a lost receipt, unless received blanks explain it.
            if book.blanks.is_empty()
                && t.get(&self.inventory.pools, &pool)
                    .map_err(|_| invalid())?
                    .is_some()
            {
                return Err(err(
                    ActionErrorCode::Integrity,
                    "Foundry stock receipt missing; repair required.",
                ));
            }
            self.inventory
                .credit(t, EndpointRef(vault), &blank, STOCK_BLANKS)
                .map_err(|_| {
                    err(
                        ActionErrorCode::ProviderRejected,
                        "Foundry stock could not be issued.",
                    )
                })?;
            book.stocked = true;
        } else {
            let receive = p["op"] == "receive";
            let proposal: Proposal =
                serde_json::from_value(p["proposal"].clone()).map_err(|_| invalid())?;
            order = proposal.order;
            let (recipe, good) = if receive {
                (BLANK_RECIPE, BLANK)
            } else {
                (RECIPE, OUTPUT)
            };
            if proposal.actor != i.actor()
                || proposal.facility != facility
                || proposal.vault != vault
                || proposal.recipe != recipe
            {
                return Err(invalid());
            }
            if receive {
                if book.blanks.contains_key(&proposal.lot.0) {
                    return Err(invalid());
                }
            } else {
                // A pair consumed an issued blank, within the registry's room.
                if book.issued() <= book.receipts.len() as u64 || book.receipts.contains_key(&order)
                {
                    return Err(invalid());
                }
                if book.receipts.len() as u64 >= limit {
                    return Err(past());
                }
            }
            let lot = t
                .get(&self.inventory.lots, &proposal.lot)
                .map_err(|_| invalid())?
                .cloned()
                .ok_or_else(invalid)?;
            let source = format!("wo/{order:016x}");
            if lot.endpoint() != EndpointRef(vault)
                || lot.commodity().as_str() != good
                || (!receive && lot.quantity() != 1)
                || !matches!(lot.lineage(),Lineage::Origin{source:s} if s.provider=="industry" && s.kind=="workorder.output" && s.id==source && s.revision==Some(1))
            {
                return Err(invalid());
            }
            if receive {
                // The produced lot becomes its blanks in the pool, under its own receipt, while
                // the registry has room for the pairs they become.
                let qty = lot.quantity();
                if book.issued().saturating_add(qty) > limit {
                    return Err(past());
                }
                self.inventory
                    .consume_product(t, &lot)
                    .map_err(|_| invalid())?;
                self.inventory
                    .credit(t, EndpointRef(vault), &blank, qty)
                    .map_err(|_| {
                        err(
                            ActionErrorCode::ProviderRejected,
                            "The blanks could not be received.",
                        )
                    })?;
                book.blanks.insert(
                    proposal.lot.0,
                    BlankReceipt {
                        order,
                        lot: proposal.lot,
                        qty,
                        owner: proposal.owner,
                        actor: i.actor(),
                    },
                );
            } else {
                self.inventory
                    .consume_product(t, &lot)
                    .map_err(|_| invalid())?;
                book.receipts.insert(
                    order,
                    Receipt {
                        order,
                        lot: proposal.lot,
                        owner: proposal.owner,
                        actor: i.actor(),
                    },
                );
            }
        }
        book.check().map_err(|_| invalid())?;
        if before.is_some() {
            t.replace(&self.book, &facility, book)
        } else {
            t.insert(&self.book, &facility, book)
        }
        .map_err(|_| invalid())?;
        let outcome = RulesValue::new(
            self.outcome.clone(),
            json!({"actor":i.actor().0,"order":order,"op":p["op"]}),
        )
        .map_err(|_| invalid())?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![i.principal().clone()]))
    }
}

fn id(s: &str) -> Result<CanonicalId, String> {
    CanonicalId::new(s).map_err(|e| e.to_string())
}
/// The name of the link that the pair of `order` makes.
pub(crate) fn pair_id(order: u64) -> Result<CanonicalId, String> {
    id(&format!("private_{order:016x}"))
}
pub(crate) fn book(ctx: &impl Reads, f: &Foundry) -> Result<Option<Fabrications>, String> {
    let handles = ctx
        .world()
        .module_state::<crate::port::families::PortHandles>()
        .ok_or("Foundry unwired")?;
    let found = ctx
        .record(&handles.families.relay_fabrications, &f.facility)
        .map_err(|e| e.to_string())?
        .cloned();
    if found.as_ref().is_some_and(|b| b.facility != f.facility) {
        return Err("Foundry receipt identity drift".into());
    }
    Ok(found)
}
/// **What the book holds**, as bare `+relaypair` counts it to an official.
pub(crate) struct Counts {
    pub(crate) stocked: bool,
    pub(crate) received: u64,
    pub(crate) issued: u64,
    pub(crate) fabricated: usize,
    /// [`installable`].
    pub(crate) limit: usize,
}
pub(crate) fn counts(w: &World, f: &Foundry, book: Option<&Fabrications>) -> Counts {
    Counts {
        stocked: book.is_some_and(|b| b.stocked),
        // Doc 48e, production G32: the blanks themselves, not their receipts.
        received: book.map_or(0, |b| b.blanks.values().map(|r| r.qty).sum()),
        issued: book.map_or(0, Fabrications::issued),
        fabricated: book.map_or(0, |b| b.receipts.len()),
        limit: installable(w, f),
    }
}
/// Whether `+relaypair/stock` is open to `actor`.
pub(crate) fn may_issue_stock(ctx: &impl Reads, actor: ObjId, f: &Foundry) -> Result<(), String> {
    if !authorized(ctx.world(), actor, f) {
        return Err("Lunar foundry authority and presence required.".into());
    }
    let book = book(ctx, f).map_err(|error| {
        tracing::warn!(%error, "tacsim: the book of the relay foundry cannot be read");
        BOOK_UNREADABLE
    })?;
    if book.as_ref().is_some_and(|b| b.stocked) {
        return Err(STOCK_ISSUED.into());
    }
    // Doc 48 unit PL.2b: the staff's stock is eight of the registry's room too.
    let limit = installable(ctx.world(), f) as u64;
    let issued = book.as_ref().map_or(0, Fabrications::issued);
    if issued.saturating_add(STOCK_BLANKS) > limit {
        return Err(BLANKS_PAST_LIMIT
            .replace("{limit}", &limit.to_string())
            .replace("{issued}", &issued.to_string()));
    }
    Ok(())
}
/// **The blanks `f`'s completed `relay_blank` orders delivered into its vault** (doc 48 unit
/// PL.2b): industry's own book of them, each order its receipt.
fn produced_into_vault(ctx: &Ctx<'_>, f: &Foundry) -> Result<u64, String> {
    let industry = ctx
        .w
        .module_state::<mush_industry::IndustryHandles>()
        .ok_or("Industry unwired")?
        .0
        .clone();
    let mut produced = 0_u64;
    crate::port::census::scan(ctx, &industry.work_orders, |wo| {
        if wo.facility() == f.facility
            && wo.recipe().pack().as_str() == PACK
            && wo.recipe().id().as_str() == BLANK_RECIPE
            && wo.destination().endpoint() == EndpointRef(f.vault)
            && matches!(wo.state(), mush_industry::WorkOrderState::Completed { .. })
        {
            produced = produced.saturating_add(u64::from(wo.quantity()));
        }
    });
    Ok(produced)
}
/// Create the authored lunar facility once; no pair or finished product is seeded.
/// An absent/held lane defers initialization, preserving the existing repair path.
pub fn boot(ctx: &mut Ctx<'_>) -> Result<(), String> {
    // Reverse physical audit runs at boot, before any rematerialization. A lost
    // mapping cannot turn an existing half back into an uncollected receipt.
    for object in ctx
        .w
        .iter()
        .filter(|o| o.behaviors.keys().any(|b| b.as_str() == CARGO_BEHAVIOR))
    {
        if !current(ctx.w)
            .is_some_and(|f| f.machines.values().any(|m| m.halves.contains(&object.id)))
        {
            return Err("Relay cargo exists without its fabrication mapping".into());
        }
    }

    let Some(store) = ctx.w.module_state::<crate::TacsimStore>() else {
        return Ok(());
    };
    if store.relay_foundry_held && store.relay_foundry.is_none() {
        return Err("Relay foundry document held; repair required".into());
    }
    if let Some(f) = current(ctx.w).cloned() {
        f.check()?;
        let facility = ctx
            .w
            .module_state::<mush_industry::IndustryStore>()
            .and_then(|s| s.facility(f.facility))
            .ok_or("Foundry facility missing")?;
        if facility.owner() != &PrincipalId::Organization(f.owner)
            || !facility.capabilities().contains(&id(KNOWHOW)?)
            || ctx
                .w
                .get(f.facility)
                .is_none_or(|o| o.location != Some(f.place))
        {
            return Err("Foundry identity drift".into());
        }
        let vault = ctx
            .w
            .module_state::<EconomyStore>()
            .and_then(|s| s.snapshot().vault(f.vault))
            .ok_or("Foundry vault missing")?;
        if vault.owner != PrincipalId::Organization(f.owner)
            || vault.backing != mush_economy::CustodyRef::Container(f.facility)
        {
            return Err("Foundry vault drift".into());
        }
        let b = book(ctx, &f)?;
        let handles = ctx
            .w
            .module_state::<crate::port::families::PortHandles>()
            .ok_or("Foundry unwired")?;
        let inventory = handles
            .inventory
            .as_ref()
            .ok_or("Foundry inventory unavailable")?;
        let key = mush_inventory::pool_key(EndpointRef(f.vault), &id(BLANK)?)
            .map_err(|e| e.to_string())?;
        // A blank pool with no book is a lost stock receipt, unless the foundry's own completed
        // blank orders into its vault explain it (doc 48 unit PL.2b: a produced blank is a
        // source with its own receipt, never a reason to refuse the boot).
        if b.is_none()
            && ctx
                .action_state(&inventory.pools, &key)
                .map_err(|e| e.to_string())?
                .is_some()
        {
            let pooled = crate::port_tick::read_pool(ctx, EndpointRef(f.vault), &id(BLANK)?)
                .map_err(|e| format!("Foundry blank pool unreadable: {e:?}"))?;
            if pooled > produced_into_vault(ctx, &f)? {
                return Err("Foundry stock receipt missing".into());
            }
        }
        for (order, machines) in &f.machines {
            let receipt = b
                .as_ref()
                .and_then(|b| b.receipts.get(order))
                .ok_or("Machine has no fabrication receipt")?;
            if ctx
                .action_state(&inventory.lots, &receipt.lot)
                .map_err(|e| e.to_string())?
                .is_some()
            {
                return Err("Fabricated lot still exists".into());
            }
            if machines.installed.iter().all(Option::is_some) {
                let reg = mush_propagation::routing::registry(ctx.w)
                    .ok_or("Installed private registry missing")?;
                let pair = reg
                    .pairs
                    .get(&pair_id(*order)?)
                    .ok_or("Installed private pair missing")?;
                for (n, half) in pair.halves.iter().enumerate() {
                    let node = reg
                        .nodes
                        .get(&half.node)
                        .ok_or("Private mounting node missing")?;
                    if half.object != machines.halves[n]
                        || Some(node.object) != machines.installed[n]
                        || Some(node.operator) != machines.operator
                        || pair.class_policy != mush_sim::relay::ClassPolicy::Private
                        || pair.capacity_units_per_ic_second != 1
                    {
                        return Err("Private installation identity drift".into());
                    }
                }
            }
            for (n, half) in machines.halves.into_iter().enumerate() {
                // Missing/destroyed machinery stays lost. Its receipt never permits reminting.
                if machines.titled[n]
                    && ctx
                        .w
                        .module_state::<EconomyStore>()
                        .and_then(|s| s.snapshot().asset(half))
                        .is_none()
                {
                    return Err("Fabricated half title missing".into());
                }
            }
        }
        return Ok(());
    }
    let lane = id(crate::definitions::content::LANE_PACK)?;
    let Some(map) = store
        .port_maps()
        .find(|m| m.pack == lane && m.entry.as_str() == "luna_port")
    else {
        return Ok(());
    };
    let (Some(place), Some(org)) = (map.presentation, map.orgs.get(&id("orbital_access")?)) else {
        return Ok(());
    };
    let owner = OrgId(org.org);
    let scope = org.root_scope;
    // A lost owning document is not permission to seed a second facility/vault.
    let knowhow = id(KNOWHOW)?;
    if ctx
        .w
        .module_state::<mush_industry::IndustryStore>()
        .is_some_and(|s| {
            s.facilities()
                .into_iter()
                .any(|f| f.capabilities().contains(&knowhow))
        })
    {
        return Err("Relay foundry exists without its owner record".into());
    }
    let facility = ctx
        .w
        .create(
            mush_core::ObjKind::Thing,
            "Lunar entanglement foundry",
            mush_core::GOD,
            Some(ObjId(place)),
        )
        .map_err(|e| e.to_string())?;
    let record = mush_industry::FacilityRecord::new(
        facility,
        PrincipalId::Organization(owner),
        [id(KNOWHOW)?].into_iter().collect(),
        1,
    )
    .map_err(|e| e.to_string())?;
    mush_industry::store::install_authored_facility(ctx, record)?;
    let vault = crate::port::apply::alloc_vault_id(ctx)?;
    mush_economy::create_vault(
        ctx,
        mush_economy::Vault {
            id: vault,
            owner: PrincipalId::Organization(owner),
            scope: Some(mush_org::OrgScopeId(scope)),
            name: "Lunar entanglement foundry output and inputs".into(),
            backing: mush_economy::CustodyRef::Container(facility),
            status: mush_economy::VaultStatus::Active,
            revision: 1,
        },
    );
    save(
        ctx,
        Foundry {
            facility,
            place: ObjId(place),
            vault,
            owner,
            machines: BTreeMap::new(),
        },
    )
}
fn object(text: &str) -> Result<ObjId, String> {
    text.trim()
        .trim_start_matches('#')
        .parse::<u32>()
        .map(ObjId)
        .map_err(|_| "Expected an object number".into())
}
fn submit(ctx: &mut Ctx<'_>, op: &str, order: u64) -> Result<(), String> {
    let action = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .and_then(|h| h.relay_fabricate.clone())
        .ok_or("Foundry unwired")?;
    let key = mush_core::IdempotencyKeyText::parse_canonical(format!(
        "relay.fabricate/{}/{op}/{order}",
        ctx.actor.0
    ))
    .map_err(|e| e.to_string())?;
    ctx.submit_authoritative(
        action,
        PerceivedRef::SelfActor,
        vec![],
        json!({"op":op}),
        key,
    );
    ctx.out.info(
        ctx.actor,
        "Foundry action submitted. Use +relaypair to inspect the committed receipt.",
    );
    Ok(())
}
/// `+relaypair/claim <work-order>=<lot>`: a completed pair order's output, fabricated.
fn claim(ctx: &mut Ctx<'_>, f: &Foundry) -> Result<(), String> {
    take_output(ctx, f, RECIPE)
}

/// **`+relaypair/receive <work-order>=<lot>`** (doc 48 unit PL.2b): one blank a completed
/// `relay_blank` order made, received into the foundry's blank pool under its own receipt, while
/// the relay registry has room for the pair it becomes.
fn receive(ctx: &mut Ctx<'_>, f: &Foundry) -> Result<(), String> {
    take_output(ctx, f, BLANK_RECIPE)
}

/// The claim's and the receive's shared checks: the actor's authority, the order completed at
/// this foundry for `recipe` and paid, its lot unlisted, and the registry's room.
fn take_output(ctx: &mut Ctx<'_>, f: &Foundry, recipe: &str) -> Result<(), String> {
    if !authorized(ctx.w, ctx.actor, f) {
        return Err("Lunar foundry authority and presence required.".into());
    }
    let pair = recipe == RECIPE;
    let order = mush_industry::WorkOrderId::parse(ctx.args.lhs().trim())
        .ok_or("Expected a work-order id")?;
    let lot = LotId(
        ctx.args
            .rhs()
            .unwrap_or_default()
            .trim()
            .parse()
            .map_err(|_| "Expected the completed output lot number")?,
    );
    let handles = ctx
        .w
        .module_state::<mush_industry::IndustryHandles>()
        .ok_or("Industry unwired")?;
    let wo = ctx
        .action_state(&handles.0.work_orders, &order)
        .map_err(|e| e.to_string())?
        .ok_or("No such work order")?;
    if !matches!(wo.state(), mush_industry::WorkOrderState::Completed { .. })
        || wo.facility() != f.facility
        || wo.recipe().pack().as_str() != PACK
        || wo.recipe().id().as_str() != recipe
        || wo.recipe().version() != PACK_VERSION
        || (pair && wo.quantity() != 1)
        || wo.destination().endpoint() != EndpointRef(f.vault)
        || !mush_economy::acts_for(ctx.w, ctx.actor, wo.beneficiary())
    {
        return Err(if pair {
            "Complete one authorized pair at the lunar foundry before collecting its output."
        } else {
            "Complete an authorized blank order at the lunar foundry before receiving its blanks."
        }
        .into());
    }
    if !paid(ctx.w, wo) {
        return Err(
            "The production budget is still settling; try again after the industry sweep.".into(),
        );
    }
    let output = id(output_of(recipe).ok_or("Not a foundry recipe")?)?;
    if ctx
        .w
        .module_state::<mush_market::MarketStore>()
        .is_some_and(|s| s.lot_listing_of(EndpointRef(f.vault), &output).is_some())
    {
        return Err("Withdraw the output sale before fabrication.".into());
    }
    // Doc 48 unit PL.2b: the registry's room, said before anything is submitted.
    let limit = installable(ctx.w, f) as u64;
    let b = book(ctx, f)?;
    // A second claim never lands. Its proposal would stay, and `landed_claims` would take it for a
    // new claim when somebody else's lands.
    if b.as_ref()
        .is_some_and(|b| b.receipts.contains_key(&order.0))
    {
        return Err(CLAIMED.into());
    }
    let issued = b.as_ref().map_or(0, Fabrications::issued);
    let fabricated = b.as_ref().map_or(0, |b| b.receipts.len() as u64);
    // A blank order's one lot carries all its blanks (the delivery is one lot a line).
    if !pair && issued.saturating_add(u64::from(wo.quantity())) > limit {
        return Err(BLANKS_PAST_LIMIT
            .replace("{limit}", &limit.to_string())
            .replace("{issued}", &issued.to_string()));
    }
    if pair && fabricated >= limit {
        return Err(PAIRS_PAST_LIMIT
            .replace("{limit}", &limit.to_string())
            .replace("{fabricated}", &fabricated.to_string()));
    }
    let proposal = Proposal {
        actor: ctx.actor,
        facility: f.facility,
        vault: f.vault,
        order: order.0,
        lot,
        owner: wo.beneficiary().clone(),
        recipe: recipe.to_owned(),
    };
    let store = ctx
        .w
        .module_state_mut::<crate::TacsimStore>()
        .ok_or("TacSim missing")?;
    if store.relay_proposals.len() >= 64 && !store.relay_proposals.contains_key(&ctx.actor) {
        return Err("Foundry offer capacity reached".into());
    }
    store.relay_proposals.insert(ctx.actor, proposal);
    if pair {
        submit(ctx, "claim", order.0)
    } else {
        // One order makes several blanks: the submission is keyed by the lot.
        submit(ctx, "receive", lot.0)
    }
}
/// Whether `+relaypair/collect` gives `actor` the pair of `order`: its receipt.
pub(crate) fn may_collect(
    ctx: &impl Reads,
    actor: ObjId,
    f: &Foundry,
    order: u64,
) -> Result<Receipt, String> {
    let w = ctx.world();
    let receipt = book(ctx, f)?
        .and_then(|b| b.receipts.get(&order).cloned())
        .filter(|r| mush_economy::acts_for(w, actor, &r.owner))
        .filter(|_| w.get(actor).and_then(|o| o.location) == Some(f.place))
        .ok_or(NOT_COLLECTED)?;
    let economy = w.module_state::<EconomyStore>().ok_or("Economy missing")?;
    if economy.is_frozen() {
        return Err("Economy held for repair".into());
    }
    if !economy.is_title_issuer(&mush_industry::industry_title_issuer()) {
        return Err("Foundry title issuer unavailable".into());
    }
    Ok(receipt)
}
fn collect(ctx: &mut Ctx<'_>, mut f: Foundry) -> Result<(), String> {
    let order = mush_industry::WorkOrderId::parse(ctx.args.lhs().trim())
        .ok_or("Expected a work-order id")?
        .0;
    let receipt = may_collect(ctx, ctx.actor, &f, order)?;
    let issuer = mush_industry::industry_title_issuer();
    if !f.machines.contains_key(&order) {
        ctx.w
            .next_id()
            .checked_add(2)
            .ok_or("Object ids exhausted")?;
        let mut halves = [ObjId(0); 2];
        for (n, half) in halves.iter_mut().enumerate() {
            *half = ctx
                .w
                .create(
                    mush_core::ObjKind::Thing,
                    &format!("Relay pair {order:016x} half {} (5 tonnes)", n + 1),
                    mush_core::GOD,
                    Some(f.place),
                )
                .map_err(|e| e.to_string())?;
        }
        for half in halves {
            bind(ctx, half, CARGO_BEHAVIOR)?;
        }
        f.machines.insert(
            order,
            Machines {
                halves,
                titled: [false, false],
                installed: [None, None],
                dismounted: None,
                operator: None,
                discovery: None,
            },
        );
        save(ctx, f.clone())?;
    }
    let mut machine = f
        .machines
        .get(&order)
        .cloned()
        .ok_or("Fabrication mapping missing")?;
    let halves = machine.halves;
    for (n, half) in halves.into_iter().enumerate() {
        if !machine.titled[n] {
            mush_economy::issue_title(ctx, half, receipt.owner.clone(), None, issuer.clone(), None)
                .map_err(|e| e.to_string())?;
            machine.titled[n] = true;
            f.machines.insert(order, machine.clone());
            save(ctx, f.clone())?;
        }
    }
    ctx.out.info(ctx.actor,format!("Pair {order:016x}: titled halves #{} and #{}. Load them into a checked cargo bay before shipping.",halves[0].0,halves[1].0));
    Ok(())
}
pub fn known_cargo(w: &World, half: ObjId) -> bool {
    if w.get(half)
        .is_some_and(|o| o.behaviors.keys().any(|b| b.as_str() == CARGO_BEHAVIOR))
    {
        return true;
    }
    current(w).is_some_and(|f| f.machines.values().any(|m| m.halves.contains(&half)))
}
pub fn cargo(w: &World, half: ObjId) -> bool {
    current(w).is_some_and(|f| {
        f.machines.values().any(|m| {
            m.halves
                .iter()
                .enumerate()
                .any(|(n, h)| *h == half && m.titled[n] && m.installed[n].is_none())
        })
    }) && w
        .get(half)
        .is_some_and(|o| !o.flags.contains(mush_core::Flags::GOING))
        && w.module_state::<EconomyStore>()
            .and_then(|s| s.snapshot().asset(half))
            .is_some_and(|a| a.lifecycle == mush_economy::AssetLifecycle::Active)
}
fn owns(w: &World, actor: ObjId, half: ObjId) -> bool {
    w.module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().asset(half))
        .is_some_and(|a| {
            !a.frozen
                && a.stolen.is_none()
                && a.lifecycle == mush_economy::AssetLifecycle::Active
                && mush_economy::acts_for(w, actor, &a.title_owner)
        })
}
/// The claims that landed, as `book` has them: their orders. Each leaves the proposals.
pub(crate) fn landed_claims(w: &mut World, book: &Fabrications) -> Vec<u64> {
    let Some(store) = w.module_state_mut::<crate::TacsimStore>() else {
        return Vec::new();
    };
    let landed = |p: &Proposal| p.recipe == RECIPE && book.receipts.contains_key(&p.order);
    let done = store.relay_proposals.extract_if(.., |_, p| landed(p));
    done.map(|(_, p)| p.order).collect()
}
/// The two ends of a half's way between a dock and the carrier's bay.
pub(crate) struct Freight {
    gallery: ObjId,
    room: ObjId,
    slot: mush_sim::SlotId,
}
/// Whether `+relaypair/load`, or `/unload`, moves `half` for `actor`.
pub(crate) fn may_move(
    w: &World,
    actor: ObjId,
    half: ObjId,
    load: bool,
) -> Result<Freight, String> {
    if !cargo(w, half) || !owns(w, actor, half) {
        return Err("No usable titled relay cargo.".into());
    }
    let helm = crate::port::coop::helm_of(w, actor).ok_or("A real carrier helm is required")?;
    let view = crate::port::ship::hull_view(w, helm.hull).ok_or("Carrier unavailable")?;
    if crate::port::voyage::voyage_blocks(w, helm.hull) {
        return Err("Cancel the filed clearance before moving cargo".into());
    }
    let crate::port::ship::Berth::Docked { map, .. } = crate::port::ship::berth_of(w, helm.hull)
    else {
        return Err("Cargo moves only at a real dock".into());
    };
    let gallery = ObjId(map.presentation.ok_or("Dock gallery missing")?);
    let (bay, room) = view.bay().ok_or("A checked cargo bay is required")?;
    let slot = mush_sim::SlotId::new(bay.slot.id.as_str()).ok_or("Invalid bay slot")?;
    if w.get(actor).and_then(|o| o.location) != Some(gallery) {
        return Err("Stand at the carrier's dock gallery".into());
    }
    if load {
        if w.get(half).and_then(|o| o.location) != Some(gallery) {
            return Err("Relay cargo is not at this dock".into());
        }
        let placed = w.module_state::<mush_sim::SpatialState>();
        let taken = placed.map_or(0, |placed| placed.occupants(room, Some(&slot)));
        if taken >= usize::try_from(bay.slot.maximum_items).unwrap_or(usize::MAX) {
            let ship = crate::port::coop::name_of(w, helm.hull);
            return Err(crate::port::tv::BAY_FULL.replace("{name}", &ship));
        }
    } else if !crate::port::vehicle::rigs_in_bay(w, &view)
        .iter()
        .any(|r| r.tv == half)
    {
        return Err("Relay cargo is not aboard this carrier".into());
    }
    Ok(Freight {
        gallery,
        room,
        slot,
    })
}
fn freight(ctx: &mut Ctx<'_>, load: bool) -> Result<(), String> {
    let half = object(ctx.args.lhs())?;
    let Freight {
        gallery,
        room,
        slot,
    } = may_move(ctx.w, ctx.actor, half, load)?;
    if load {
        mush_sim::place_interior(ctx, half, room, Some(slot)).map_err(|e| e.to_string())?;
    } else {
        mush_sim::unplace(ctx, half, "Relay cargo discharged at dock")
            .map_err(|e| e.to_string())?;
        ctx.w.move_to(half, gallery).map_err(|e| e.to_string())?;
    }
    ctx.out.pin_deferred();
    ctx.out.info(
        ctx.actor,
        format!(
            "Relay cargo #{} {} (5 tonnes, one bay slot).",
            half.0,
            if load { "loaded" } else { "unloaded" }
        ),
    );
    Ok(())
}
fn command(ctx: &mut Ctx<'_>) -> Result<(), String> {
    let mutating_switch = ctx.switches.has("install")
        || ctx.switches.has("discover")
        || ctx.switches.has("stock")
        || ctx.switches.has("claim")
        || ctx.switches.has("receive")
        || ctx.switches.has("collect")
        || ctx.switches.has("load")
        || ctx.switches.has("unload");
    if current(ctx.w).is_none() {
        if !mutating_switch {
            // Review B-27: bare `+relaypair` is a pure read and must never create foundry state.
            ctx.out.info(
                ctx.actor,
                "The lunar relay foundry has not been commissioned yet.",
            );
            return Ok(());
        }
        boot(ctx)?;
    }
    let f = working(ctx.w)?.clone();
    if ctx.switches.has("install") {
        return install_half(ctx, f);
    }
    if ctx.switches.has("discover") {
        return discover(ctx, f);
    }
    if ctx.switches.has("stock") {
        may_issue_stock(ctx, ctx.actor, &f)?;
        return submit(ctx, "stock", 0);
    }
    if ctx.switches.has("claim") {
        return claim(ctx, &f);
    }
    if ctx.switches.has("receive") {
        return receive(ctx, &f);
    }
    if ctx.switches.has("collect") {
        return collect(ctx, f);
    }
    if ctx.switches.has("load") {
        return freight(ctx, true);
    }
    if ctx.switches.has("unload") {
        return freight(ctx, false);
    }
    ctx.out.info(ctx.actor,format!("Lunar relay foundry #{} at #{}; org:{}; vault {}. Recipe {PACK}/{RECIPE}/{PACK_VERSION} consumes one relay blank and two instrument boards; {PACK}/{BLANK_RECIPE}/{PACK_VERSION} makes the blanks. No installed link is produced.",f.facility.0,f.place.0,f.owner.0,f.vault.0));
    if authorized(ctx.w, ctx.actor, &f) {
        let b = book(ctx, &f)?;
        let Counts {
            stocked,
            received,
            issued,
            fabricated,
            limit,
        } = counts(ctx.w, &f, b.as_ref());
        ctx.out.info(
            ctx.actor,
            format!(
                "Original blank stock issued: {stocked}; blanks received: {received}; blanks issued: {issued} / {limit}; fabrication receipts: {fabricated} / {limit}."
            ),
        );
        if let Some(b) = b {
            for r in b.receipts.values() {
                ctx.out.info(
                    ctx.actor,
                    format!(
                        "Work order {:016x}, consumed lot {}, collected: {}",
                        r.order,
                        r.lot.0,
                        f.machines.contains_key(&r.order)
                    ),
                );
            }
        }
    }
    Ok(())
}
pub fn register(reg: &mut mush_core::Registrar<'_>) -> Result<(), mush_core::ModError> {
    reg.persist_delegation(
        crate::NS,
        "faction",
        "R9 private relay discovery is consumed through the faction owner API",
    )?;
    reg.persist_delegation(
        crate::NS,
        "npc",
        "R9 physical relay inspection files an actual knowledge observation",
    )?;
    reg.persist_delegation(
        crate::NS,
        "industry",
        "R9 authored lunar foundry facility uses the industry's owner API",
    )?;
    let mut cargo = mush_core::BehaviorSpec::new(
        mush_core::BehaviorId::new(CARGO_BEHAVIOR)
            .map_err(|e| mush_core::ModError::msg(e.to_string()))?,
    );
    cargo.allowed_kinds = vec![mush_core::ObjKind::Thing];
    reg.behavior(cargo)?;
    reg.detach_gate(std::sync::Arc::new(CargoGate));
    reg.hook(
        mush_core::HookPoint::CarryAttempt,
        std::sync::Arc::new(CargoGate),
    );
    reg.hook(
        mush_core::HookPoint::MoveAttempt,
        std::sync::Arc::new(CargoGate),
    );
    reg.classify_commands(mush_core::CommandCompatibility::Authoritative);
    let result=reg.command(mush_core::CommandSpec{name:"+relaypair".into(),shape:mush_core::ArgShape::EqPair,
        switches:["stock","claim","receive","collect","load","unload","install","discover"].into_iter().map(Into::into).collect(),
        help:"+relaypair; /stock; /claim <work-order>=<output-lot>; /receive <work-order>=<blank-lot>; /collect <work-order>; /load #half; /unload #half; /install #half=#mount org:id; /discover #half".into(),..Default::default()},
        std::sync::Arc::new(|ctx: &mut Ctx<'_>|command(ctx).map_err(mush_core::CmdError::msg)));
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    result
}

fn bind(ctx: &mut Ctx<'_>, object: ObjId, behavior: &str) -> Result<(), String> {
    ctx.w
        .attach_behavior(
            object,
            mush_core::BehaviorId::new(behavior).map_err(|e| e.to_string())?,
            mush_core::BehaviorBinding {
                schema_version: 1,
                attached_by: ctx.actor,
                attached_at: ctx.w.now(),
            },
        )
        .map_err(|e| e.to_string())
}
fn healthy(w: &World, object: ObjId) -> bool {
    mush_tactics::module::unit_of(w, object).is_some_and(|u| {
        ["core", "power"].iter().all(|s| {
            let (Ok(section), Ok(cell)) = (
                mush_tactics::SectionId::new(s),
                mush_tactics::CellId::new("internals"),
            ) else {
                return false;
            };
            u.cell(&mush_tactics::CellAddr::Section { section, cell })
                .is_some_and(|c| c.current > 0)
        })
    })
}
/// The relay registry, when every machine in it is in its place. What is wrong goes to the log alone, because it
/// names a pair that need not be the reader's.
fn sound_registry(w: &World) -> Result<&mush_sim::relay::RelayRegistry, String> {
    let registry = mush_propagation::routing::registry(w).ok_or("Relay registry missing")?;
    registry.reconcile(w).map_err(|error| {
        tracing::warn!(%error, "relay: the registry does not agree with the world");
        "The relay registry needs repair"
    })?;
    Ok(registry)
}
fn install_half(ctx: &mut Ctx<'_>, mut f: Foundry) -> Result<(), String> {
    let half = object(ctx.args.lhs())?;
    let mut args = ctx.args.rhs().unwrap_or_default().split_whitespace();
    let node = object(
        args.next()
            .ok_or("Name an owned mounting object and operator org")?,
    )?;
    let operator = OrgId(
        args.next()
            .and_then(|s| s.strip_prefix("org:"))
            .and_then(|s| s.parse().ok())
            .ok_or("Name the independent operator as org:id")?,
    );
    let (order, n) = f
        .machines
        .iter()
        .find_map(|(order, m)| {
            m.halves
                .iter()
                .position(|h| *h == half)
                .map(|n| (*order, n))
        })
        .filter(|_| owns(ctx.w, ctx.actor, half))
        .ok_or(NOT_INSTALLED)?;
    let mut m = f
        .machines
        .get(&order)
        .cloned()
        .ok_or("Fabrication missing")?;
    if m.dismounted.is_some() {
        return Err("A removed Fleet pair must use +relayfleet/refit".into());
    }
    if m.installed[n].is_some() {
        return Err("That half is already installed".into());
    }
    let here = ctx
        .w
        .get(ctx.actor)
        .and_then(|o| o.location)
        .filter(|r| {
            ctx.w.get(*r).is_some_and(|o| {
                o.kind == mush_core::ObjKind::Room && !o.flags.contains(mush_core::Flags::GOING)
            })
        })
        .ok_or("No physical room")?;
    let mount = ctx.w.get(node).ok_or("No mounting object")?;
    if !cargo(ctx.w, half)
        || ctx.w.get(half).and_then(|o| o.location) != Some(here)
        || mount.flags.contains(mush_core::Flags::GOING)
        || mount.kind != mush_core::ObjKind::Thing
        || mount.location != Some(here)
        || !mush_core::perm::controls(ctx.w, ctx.actor, node)
        || m.halves.contains(&node)
        || f.machines
            .values()
            .any(|m| m.installed.contains(&Some(node)))
        || mush_tactics::module::unit_of(ctx.w, node).is_some()
        || mount.behaviors.keys().any(|b| {
            [
                mush_sim::relay::NODE_BEHAVIOR,
                mush_sim::relay::HALF_BEHAVIOR,
            ]
            .contains(&b.as_str())
        })
        || !mush_economy::acts_for(ctx.w, ctx.actor, &PrincipalId::Organization(operator))
        || m.operator.is_some_and(|o| o != operator)
    {
        return Err(NOT_INSTALLED.into());
    }
    let mut registry = sound_registry(ctx.w)?.clone();
    if operator == registry.operator {
        return Err("Use an independent private operator".into());
    }
    if registry.nodes.len() + 2 > mush_sim::relay::MAX_NODES
        || registry.pairs.len() + 1 > mush_sim::relay::MAX_PAIRS
    {
        return Err("Relay registry capacity reached".into());
    }
    if let Some(other) = m.installed[1 - n] {
        if !healthy(ctx.w, other)
            || !owns(ctx.w, ctx.actor, m.halves[1 - n])
            || ctx.w.get(m.halves[1 - n]).is_none_or(|h| {
                h.location != Some(other) || h.flags.contains(mush_core::Flags::GOING)
            })
        {
            return Err(
                "The other mounting station or its titled half is damaged, missing or unavailable"
                    .into(),
            );
        }
        // Asked last, so that only somebody who owns both halves hears that the other one stands here.
        if ctx.w.get(other).and_then(|o| o.location) == Some(here) {
            return Err("The two halves need distinct places".into());
        }
    }
    mush_sim::relay::check_installer(ctx)?;
    registry
        .revision
        .checked_add(1)
        .ok_or("Relay revisions exhausted")?;
    if registry.pairs.contains_key(&pair_id(order)?) {
        return Err("Private pair identity already registered".into());
    }
    let catalog = crate::builtin_definitions()?;
    let spec = catalog
        .units
        .get(crate::relay_loss::STATION)
        .ok_or("Station schema unavailable")?;
    m.installed[n] = Some(node);
    m.operator = Some(operator);
    if let [Some(a), Some(b)] = m.installed {
        let pair_id = pair_id(order)?;
        let mut halves = Vec::new();
        for (index, mount) in [a, b].into_iter().enumerate() {
            let node_id = id(&format!("private_{order:016x}_{index}"))?;
            if registry.nodes.contains_key(&node_id) {
                return Err("Private node identity already registered".into());
            }
            let place = ctx
                .w
                .get(mount)
                .and_then(|o| o.location)
                .filter(|p| {
                    ctx.w.get(*p).is_some_and(|o| {
                        o.kind == mush_core::ObjKind::Room
                            && !o.flags.contains(mush_core::Flags::GOING)
                    })
                })
                .ok_or("Mount location missing")?;
            if ctx.w.get(m.halves[index]).is_none_or(|o| {
                o.behaviors.keys().any(|b| {
                    [
                        mush_sim::relay::NODE_BEHAVIOR,
                        mush_sim::relay::HALF_BEHAVIOR,
                    ]
                    .contains(&b.as_str())
                })
            }) {
                return Err("Private half has a conflicting installation".into());
            }
            registry.nodes.insert(
                node_id.clone(),
                mush_sim::relay::RelayNode {
                    object: mount,
                    place,
                    label: format!("Private relay {order:016x}/{}", index + 1),
                    operator,
                    coverage: vec![place],
                },
            );
            halves.push(mush_sim::relay::RelayHalf {
                id: id(&format!("private_{order:016x}_half_{index}"))?,
                object: m.halves[index],
                node: node_id,
                enabled: true,
                powered: true,
                staffed: true,
                destroyed: false,
                damaged: false,
            });
        }
        registry.pairs.insert(
            pair_id,
            mush_sim::relay::RelayPair {
                halves: halves.try_into().map_err(|_| "Pair identity error")?,
                capacity_units_per_ic_second: 1,
                class_policy: mush_sim::relay::ClassPolicy::Private,
            },
        );
        registry.revision = registry
            .revision
            .checked_add(1)
            .ok_or("Relay revisions exhausted")?;
        registry.validate()?;
    }
    f.machines.insert(order, m.clone());
    f.check()?;
    // All topology, identity, permissions and bounds were checked before the
    // first physical mutation. These post-images share the durable legacy batch.
    mush_tactics::module::create_unit(ctx, node, spec)?;
    ctx.w.move_to(half, node).map_err(|e| e.to_string())?;
    if let [Some(a), Some(b)] = m.installed {
        for (index, mount) in [a, b].into_iter().enumerate() {
            bind(ctx, mount, mush_sim::relay::NODE_BEHAVIOR)?;
            bind(ctx, m.halves[index], mush_sim::relay::HALF_BEHAVIOR)?;
        }
        mush_sim::relay::install(ctx, registry)?;
    }
    save(ctx, f)?;
    ctx.out.info(ctx.actor,format!("Half #{} installed at #{}. Pair private_{order:016x} activates when both distinct stations are installed.",half.0,node.0));
    Ok(())
}
/// **The halves that stand installed in `actor`'s room and that `look` at their mounts shows them**, each with the
/// order of its pair, by number. Where the other half of one is, and whether it is up, is for no reader of this.
/// The Concord Fleet's own pair is left out: the Postmaster consented to it, so it is no private pair to discover.
pub(crate) fn halves_here(ctx: &impl Reads, actor: ObjId) -> Vec<(ObjId, u64)> {
    let w = ctx.world();
    let here = w.get(actor).and_then(|o| o.location);
    let fleets = crate::relay_mobile::current(w).and_then(|p| p.refit);
    let machines = current(w).into_iter().flat_map(|f| &f.machines);
    let mut found: Vec<(ObjId, u64)> = machines
        .filter(|(order, _)| Some(**order) != fleets)
        .flat_map(|(order, m)| {
            let mounts = m.halves.into_iter().zip(m.installed);
            mounts.filter_map(|(half, mount)| Some((half, mount?, *order)))
        })
        .filter(|(half, mount, _)| {
            here.is_some()
                && w.get(*mount).and_then(|o| o.location) == here
                && ctx.look_shows(actor, *mount, *half)
        })
        .map(|(half, _, order)| (half, order))
        .collect();
    found.sort_unstable();
    found
}
fn discover(ctx: &mut Ctx<'_>, mut f: Foundry) -> Result<(), String> {
    let half = object(ctx.args.lhs())?;
    let here = ctx.w.get(ctx.actor).and_then(|o| o.location);
    let (order, m) = halves_here(ctx, ctx.actor)
        .into_iter()
        .find(|(found, _)| *found == half)
        .and_then(|(_, order)| Some((order, f.machines.get(&order)?.clone())))
        .filter(|(_, m)| m.installed.iter().all(Option::is_some))
        .ok_or(NOT_DISCOVERED)?;
    let here = here.ok_or(NOT_DISCOVERED)?;
    if let Some(front) = m.discovery {
        ctx.out.info(
            ctx.actor,
            format!("This discovery is already recorded in anti-proliferation front #{front}."),
        );
        return Ok(());
    }
    let source = format!("relay.private/{order:016x}");
    mush_npc::file_observation(ctx,mush_npc::IntelRecord{informant:ctx.actor,principal:mush_faction::Principal::Character(ctx.actor),subject:half,
        subject_name:format!("Private relay {order:016x}"),kind:mush_npc::IntelKind::ServiceEvidence,
        detail:"Physical inspection confirms a private entangled pair, independent of the Malapert Exchange.".into(),room_name:format!("Room #{}",here.0),
        provenance:source.clone(),ts:ctx.w.now()})?;
    let front = mush_faction::record_relay_discovery(
        ctx,
        f.owner,
        mush_canon::CanonDraft {
            kind: "relay.private_discovered".into(),
            summary: format!(
                "A private entangled relay pair {order:016x} has been physically discovered; the Concord's anti-proliferation campaign advances."
            ),
            entities: vec![ctx.actor, half],
            scope: mush_canon::CanonScope::Public,
            ic_time: ctx.w.world_ic_now().at,
            source,
            detail: json!({"order":order,"half":half.0}),
        },
    )?;
    if let Some(m) = f.machines.get_mut(&order) {
        m.discovery = Some(front.0);
    }
    save(ctx, f)?;
    ctx.out.info(
        ctx.actor,
        format!(
            "Discovery filed and consumed by anti-proliferation front #{}.",
            front.0
        ),
    );
    Ok(())
}
struct CargoGate;
fn protected(w: &World, o: ObjId) -> bool {
    if known_cargo(w, o) {
        return true;
    }
    current(w).is_some_and(|f| {
        f.machines.values().any(|m| {
            m.halves.contains(&o)
                || m.installed.contains(&Some(o))
                || m.dismounted.is_some_and(|nodes| nodes.contains(&o))
        })
    })
}
impl mush_core::EventHook for CargoGate {
    fn carry_attempt(
        &self,
        ctx: &mush_core::HookReadContext<'_>,
        _: ObjId,
        o: ObjId,
        _: ObjId,
    ) -> Result<(), mush_proto::RichText> {
        if protected(ctx.world(), o) {
            Err(mush_proto::RichText::tag(
                "error",
                "Relay machinery moves through its checked carrier bay workflow.",
            ))
        } else {
            Ok(())
        }
    }
    fn move_attempt(
        &self,
        ctx: &mush_core::HookReadContext<'_>,
        o: ObjId,
        _: Option<ObjId>,
        _: ObjId,
    ) -> Result<(), mush_proto::RichText> {
        if protected(ctx.world(), o) {
            Err(mush_proto::RichText::tag(
                "error",
                "Relay machinery moves through its checked carrier bay workflow.",
            ))
        } else {
            Ok(())
        }
    }
}

impl mush_core::DetachGate for CargoGate {
    fn check(
        &self,
        w: &World,
        _: &mush_core::Registry,
        _: ObjId,
        obj: ObjId,
        behavior: &mush_core::BehaviorId,
    ) -> Result<(), String> {
        if behavior.as_str() == CARGO_BEHAVIOR && known_cargo(w, obj) {
            Err("Relay cargo identity is still referenced by its fabrication receipt".into())
        } else {
            Ok(())
        }
    }
}

/// What a refit fits, and where: the pair of `order` to the hull and the Lunar dock.
pub(crate) struct Fit {
    order: u64,
    operator: OrgId,
    machines: Machines,
    registry: mush_sim::relay::RelayRegistry,
    revision: u64,
    pair: CanonicalId,
    node_ids: [CanonicalId; 2],
    places: [ObjId; 2],
}
/// Whether `actor` may fit the pair of `order` to `hull` for `operator`. That the registry has no room for
/// another pair is for [`fit_mobile`] to say: it tells how many private pairs there are.
pub(crate) fn may_fit(
    w: &World,
    actor: ObjId,
    order: u64,
    hull: ObjId,
    operator: OrgId,
) -> Result<Fit, String> {
    let f = current(w).ok_or("Foundry missing")?;
    let m = f
        .machines
        .get(&order)
        .filter(|m| m.halves.iter().all(|half| owns(w, actor, *half)))
        .ok_or(NOT_FITTED)?;
    let (_, room) = crate::relay_mobile::capability(w, hull)
        .ok_or("A checked capital relay socket is required")?;
    let crate::port::ship::Berth::Docked { map, .. } = crate::port::ship::berth_of(w, hull) else {
        return Err("Refit requires the real Lunar berth".into());
    };
    if map.entry.as_str() != "luna_port"
        || map.presentation != Some(f.place.0)
        || w.get(actor).and_then(|o| o.location) != Some(f.place)
        || crate::port::voyage::voyage_blocks(w, hull)
        || m.installed.iter().any(Option::is_some)
        || m.halves
            .iter()
            .any(|h| !cargo(w, *h) || w.get(*h).and_then(|o| o.location) != Some(f.place))
        || !mush_economy::acts_for(w, actor, &PrincipalId::Organization(operator))
    {
        return Err(NOT_FITTED.into());
    }
    let unit = mush_tactics::module::unit_of(w, hull).ok_or("Capital structure missing")?;
    if ["hull", "power"]
        .into_iter()
        .any(|s| crate::relay_loss::internals(unit, s).is_none_or(|n| n == 0))
    {
        return Err("Repair the cruiser before refitting".into());
    }
    let r = sound_registry(w)?;
    let pair = pair_id(order)?;
    if r.pairs.contains_key(&pair) || operator == r.operator {
        return Err(NO_CAPACITY.into());
    }
    let revision = r
        .revision
        .checked_add(1)
        .ok_or("Relay revisions exhausted")?;
    let node_ids = [
        id(&format!("private_{order:016x}_0"))?,
        id(&format!("private_{order:016x}_1"))?,
    ];
    if node_ids
        .iter()
        .any(|n| r.nodes.contains_key(n) || r.losses.contains_key(n))
    {
        return Err("Fleet node identity conflict or terminal loss".into());
    }
    let places = [f.place, room];
    if let Some(nodes) = m.dismounted {
        for (n, mount) in nodes.into_iter().enumerate() {
            if w.get(mount).and_then(|o| o.location) != Some(places[n]) || !healthy(w, mount) {
                return Err("The original Fleet cradle needs repair".into());
            }
        }
    }
    Ok(Fit {
        order,
        operator,
        machines: m.clone(),
        registry: r.clone(),
        revision,
        pair,
        node_ids,
        places,
    })
}

/// The Fleet yard fits both actually fabricated halves while the real hull is
/// docked at Luna. This moves local hardware into mounts; it never creates output.
pub(crate) fn fit_mobile(ctx: &mut Ctx<'_>, fit: Fit) -> Result<(), String> {
    let Fit {
        order,
        operator,
        machines: mut m,
        registry: mut r,
        revision,
        pair,
        node_ids,
        places,
    } = fit;
    if r.pairs.len() + 1 > mush_sim::relay::MAX_PAIRS
        || r.nodes.len() + 2 > mush_sim::relay::MAX_NODES
    {
        return Err(NO_CAPACITY.into());
    }
    mush_sim::relay::check_installer(ctx)?;
    let mut f = current(ctx.w).cloned().ok_or("Foundry missing")?;
    let catalog = crate::builtin_definitions()?;
    let spec = catalog
        .units
        .get(crate::relay_loss::STATION)
        .ok_or("Station schema missing")?;
    let mut halves = Vec::new();
    for (n, place) in places.into_iter().enumerate() {
        let node_id = node_ids[n].clone();
        let mount = if let Some(nodes) = m.dismounted {
            nodes[n]
        } else {
            let mount = ctx
                .w
                .create(
                    mush_core::ObjKind::Thing,
                    if n == 0 {
                        "Fleet Lunar relay cradle"
                    } else {
                        "Fleet mobile relay cradle"
                    },
                    ctx.actor,
                    Some(place),
                )
                .map_err(|e| e.to_string())?;
            mush_tactics::module::create_unit(ctx, mount, spec)?;
            mount
        };
        ctx.w
            .move_to(m.halves[n], mount)
            .map_err(|e| e.to_string())?;
        bind(ctx, mount, mush_sim::relay::NODE_BEHAVIOR)?;
        bind(ctx, m.halves[n], mush_sim::relay::HALF_BEHAVIOR)?;
        m.installed[n] = Some(mount);
        r.nodes.insert(
            node_id.clone(),
            mush_sim::relay::RelayNode {
                object: mount,
                place,
                label: if n == 0 {
                    "Concord Fleet lunar anchor".into()
                } else {
                    "Concord Fleet mobile half".into()
                },
                operator,
                coverage: vec![place],
            },
        );
        halves.push(mush_sim::relay::RelayHalf {
            id: id(&format!("private_{order:016x}_half_{n}"))?,
            object: m.halves[n],
            node: node_id,
            enabled: true,
            powered: true,
            staffed: true,
            destroyed: false,
            damaged: false,
        });
    }
    r.pairs.insert(
        pair,
        mush_sim::relay::RelayPair {
            halves: halves
                .try_into()
                .map_err(|_| "Fleet pair identity failure")?,
            capacity_units_per_ic_second: 1,
            class_policy: mush_sim::relay::ClassPolicy::Private,
        },
    );
    r.revision = revision;
    m.operator = Some(operator);
    m.dismounted = None;
    f.machines.insert(order, m);
    mush_sim::relay::install(ctx, r)?;
    save(ctx, f)
}

/// What a removal takes out: the pair of `order`, from its two mounts.
pub(crate) struct Removal {
    order: u64,
    machines: Machines,
    mounts: [ObjId; 2],
    registry: mush_sim::relay::RelayRegistry,
    pair_id: CanonicalId,
    pair: mush_sim::relay::RelayPair,
}
/// Whether `actor` may remove the pair of `order` from `hull`.
/// Lost hardware cannot be removed and remounted to erase a terminal loss.
pub(crate) fn may_remove(
    w: &World,
    actor: ObjId,
    order: u64,
    hull: ObjId,
) -> Result<Removal, String> {
    let f = current(w).ok_or("Foundry absent")?;
    let m = f.machines.get(&order).ok_or("Fabrication absent")?;
    let [Some(a), Some(b)] = m.installed else {
        return Err("Fleet pair is already removed".into());
    };
    let crate::port::ship::Berth::Docked { map, .. } = crate::port::ship::berth_of(w, hull) else {
        return Err("Removal requires the real Lunar berth".into());
    };
    if map.entry.as_str() != "luna_port"
        || w.get(actor).and_then(|o| o.location) != Some(f.place)
        || crate::port::voyage::voyage_blocks(w, hull)
    {
        return Err("Removal requires an idle cruiser and its commander on the Lunar dock".into());
    }
    let r = sound_registry(w)?;
    let pair_id = pair_id(order)?;
    let pair = r.pairs.get(&pair_id).cloned().ok_or("Fleet pair absent")?;
    if pair.halves.iter().enumerate().any(|(n, h)| {
        h.object != m.halves[n]
            || r.nodes
                .get(&h.node)
                .is_none_or(|v| Some(v.object) != m.installed[n])
            || h.destroyed
            || r.losses.contains_key(&h.node)
    }) {
        return Err("Lost or inconsistent Fleet hardware cannot be removed for reuse".into());
    }
    Ok(Removal {
        order,
        machines: m.clone(),
        mounts: [a, b],
        registry: r.clone(),
        pair_id,
        pair,
    })
}

/// Remove at the original yard, retaining the manufactured identities and cradles.
pub(crate) fn remove_mobile(ctx: &mut Ctx<'_>, removal: Removal) -> Result<(), String> {
    let Removal {
        order,
        machines: mut m,
        mounts,
        registry: mut r,
        pair_id,
        pair,
    } = removal;
    mush_sim::relay::check_installer(ctx)?;
    let mut f = current(ctx.w).cloned().ok_or("Foundry absent")?;
    r.revision = r
        .revision
        .checked_add(1)
        .ok_or("Relay revisions exhausted")?;
    let node_binding =
        mush_core::BehaviorId::new(mush_sim::relay::NODE_BEHAVIOR).map_err(|e| e.to_string())?;
    let half_binding =
        mush_core::BehaviorId::new(mush_sim::relay::HALF_BEHAVIOR).map_err(|e| e.to_string())?;
    for (n, mount) in mounts.into_iter().enumerate() {
        ctx.w
            .detach_behavior(mount, &node_binding)
            .map_err(|e| e.to_string())?;
        ctx.w
            .detach_behavior(m.halves[n], &half_binding)
            .map_err(|e| e.to_string())?;
        ctx.w
            .move_to(m.halves[n], f.place)
            .map_err(|e| e.to_string())?;
        r.nodes.remove(&pair.halves[n].node);
    }
    r.pairs.remove(&pair_id);
    m.installed = [None, None];
    m.operator = None;
    m.dismounted = Some(mounts);
    f.machines.insert(order, m);
    mush_sim::relay::install(ctx, r)?;
    save(ctx, f)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn receipt(order: u64, lot: u64) -> Receipt {
        Receipt {
            order,
            lot: LotId(lot),
            owner: PrincipalId::Object(ObjId(9)),
            actor: ObjId(9),
        }
    }

    fn blanks(order: u64, lot: u64, qty: u64) -> (u64, BlankReceipt) {
        (
            lot,
            BlankReceipt {
                order,
                lot: LotId(lot),
                qty,
                owner: PrincipalId::Object(ObjId(9)),
                actor: ObjId(9),
            },
        )
    }

    /// **Doc 48 unit PL.2b: the book counts every blank it issued and bounds them**: the staff's
    /// stock of eight and each received lot's blanks are issued; a pair needs an issued blank; a
    /// produced lot is received once and never also a pair's; the issued stay within the
    /// registry's structural bound, two nodes a pair.
    #[test]
    fn pl2b_the_book_counts_and_bounds_the_blanks_it_issued() {
        assert_eq!(MAX_PAIRS, mush_sim::relay::MAX_NODES / 2);
        let mut book = Fabrications {
            facility: ObjId(7),
            stocked: false,
            receipts: BTreeMap::new(),
            blanks: BTreeMap::new(),
        };
        assert_eq!(book.issued(), 0);
        book.receipts.insert(1, receipt(1, 11));
        assert!(book.check().is_err(), "a pair with no blank issued");
        book.blanks.extend([blanks(2, 21, 5)]);
        assert_eq!(book.issued(), 5);
        assert_eq!(book.check(), Ok(()), "received blanks issue the pair's");
        book.stocked = true;
        assert_eq!(book.issued(), 13);
        assert_eq!(book.check(), Ok(()));
        book.blanks.extend([blanks(3, 11, 1)]);
        assert!(book.check().is_err(), "a pair's lot received as blanks");
        book.blanks.remove(&11);
        book.blanks.extend([blanks(3, 31, 0)]);
        assert!(book.check().is_err(), "a receipt of no blanks");
        book.blanks.remove(&31);
        book.blanks.extend([blanks(4, 41, 4)]);
        assert_eq!(book.issued(), 17);
        assert!(book.check().is_err(), "past two nodes a pair");
        // The wire: an old book (no blanks) reads, and an empty map is not written.
        book.blanks.clear();
        let wire = serde_json::to_value(&book).expect("serializes");
        assert!(wire.get("blanks").is_none(), "{wire}");
        let back: Fabrications = serde_json::from_value(wire).expect("reads");
        assert_eq!(back, book);
    }

    #[test]
    fn review_b27_bare_relaypair_is_read_only_when_foundry_uncommissioned() {
        use mush_core::module::GameModule;
        use smol_str::SmolStr;
        use std::sync::Arc;
        struct FoundryOnlyModule;
        impl GameModule for FoundryOnlyModule {
            fn name(&self) -> &'static str {
                "tacsim"
            }

            fn register(
                &mut self,
                reg: &mut mush_core::Registrar<'_>,
            ) -> Result<(), mush_core::ModError> {
                reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
                reg.command(
                    mush_core::CommandSpec {
                        name: "+relaypair".into(),
                        shape: mush_core::ArgShape::EqPair,
                        switches: [
                            "install", "discover", "stock", "claim", "receive", "collect", "load",
                            "unload",
                        ]
                        .into_iter()
                        .map(SmolStr::new)
                        .collect(),
                        ..Default::default()
                    },
                    Arc::new(|ctx: &mut Ctx<'_>| command(ctx).map_err(mush_core::CmdError::msg)),
                )?;
                Ok(())
            }
        }
        let mut tw = mush_testkit::TestWorld::with_modules(vec![Box::new(FoundryOnlyModule)]);
        let pilot = tw.spawn_player("Pilot");
        assert!(current(tw.world()).is_none());
        let events = tw.run(pilot, "+relaypair");
        let text = events
            .iter()
            .filter_map(|(_, ev)| match ev {
                mush_proto::OutputEvent::Sys(rt) => Some(rt.to_plain_text()),
                _ => None,
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            text.contains("not been commissioned yet"),
            "expected read-only notice, got: {text}"
        );
        assert!(
            current(tw.world()).is_none(),
            "B-27: bare +relaypair must not create foundry state"
        );
    }
}
