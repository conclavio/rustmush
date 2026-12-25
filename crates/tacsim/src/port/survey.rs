//! Occator's finite survey board. Contract money stays in the economy; accepted
//! work and completion evidence live in the authoritative survey family.

mod standing;

use mush_core::{CanonicalId, CmdError, Ctx, ObjId, World};
use mush_economy::{
    AcceptOutcome, AccountId, AccountStatus, Amount, ConsentSurface, Consideration,
    ConsiderationSpec, ContractId, ContractRoles, ContractSpec, ContractState, ContractTerms,
    EconomicClock, EconomicDeadline, EconomicVisibility, EconomyStore, EvidenceKind, Expiry,
    ExternalRef, OutcomeTerms, PayoutShare, Share, TypedCondition,
};
use mush_org::{OrgId, PrincipalId};

use crate::port::families::PortHandles;
use crate::port_tick::Reads;
use crate::store::TacsimStore;
use crate::surface::survey::{SurveyKey, SurveyRecord};

/// Player command.
pub const SURVEY_VERB: &str = "+survey";
/// The stable fact namespace, composed only with the game layer.
pub const FACT_PROVIDER: &str = "tacsim.survey";
/// Proof of completed commissioned work, not a disclosure of the pilot's chart.
pub const FACT_KIND: &str = "tacsim.survey.logged";
/// The contractor's recorded withdrawal returns the reward to Occator.
pub const CANCEL_FACT_KIND: &str = "tacsim.survey.cancelled";
/// Work completed at the deadline has one more IC day to settle.
pub const SETTLEMENT_GRACE_IC: i64 = 86_400;
/// Command syntax.
pub const SURVEY_USAGE: &str =
    "Usage: +survey [<id>]  or  +survey/accept <id> [go]  or  +survey/cancel <id> [go]";
/// Command help.
pub const SURVEY_HELP: &str = "+survey  --  Occator's survey commissions. Each commission pays \
    500.00cr for fresh detailed soundings of all 256 pockets in one block, within 28 IC days. \
    +survey <id> shows its terms and your progress. +survey/accept <id> previews; add go to file. \
    Occator reserves the reward after the filing lands. Sound and quiet sound both count, by hand \
    or plan; work must begin strictly after the acceptance time. One commission per account at a time, and \
    one payment per board entry. New commissions grant +10 Occator standing when completed and paid; \
    the acceptance preview lists any authored effects on other institutions. \
    +survey/cancel <id> [go] returns unfinished funding to Occator.";
const UNAVAILABLE: &str = "Occator's survey board cannot be read right now.";
const NO_ACCOUNT: &str = "Occator needs your own active credit account and a registered pilot account before it can commission you.";
const TAKEN: &str = "That commission is already taken or completed.";
const BUSY: &str = "Your account already has an unfinished survey commission.";
const UNFUNDED: &str = "Occator cannot fund that commission right now; nothing was charged.";
/// A cap of the contracts stands in the way: `{why}`.
const NO_ROOM: &str = "The commission cannot be filed: {why}.";
const NOT_YOURS: &str = "You hold no unfinished commission by that name.";

/// One authored, globally finite commission. A paid entry never reopens; future
/// boards must use new IDs instead of paying again for the same retained proof.
#[derive(Clone, Copy, Debug)]
pub struct SurveyOffer {
    pub id: &'static str,
    pub site: &'static str,
    pub site_name: &'static str,
    pub block: u8,
    pub reward_minor: i64,
    pub term_ic_s: i64,
    pub revision: u64,
    /// Beneficiary standing granted only for the paid, completed commission.
    pub standing: i16,
    /// Explicit adverse consequences; the shipped surveys harm no other institution.
    pub secondary_effects: &'static [SurveySecondaryEffect],
}

#[derive(Clone, Copy, Debug)]
pub struct SurveySecondaryEffect {
    /// A legal person authored in the programme port's organization map.
    pub organization: &'static str,
    pub delta: i16,
}

/// Every shipped survey's term, accepted to deadline: **28 IC days** (7 until the owner's
/// rule of 2026-11-04 that a timer waiting on an absent player's response allows at least 28
/// IC days; doc 39's cut notes).
pub const SURVEY_TERM_IC_S: i64 = 28 * 86_400;

const OFFERS: [SurveyOffer; 4] = [
    SurveyOffer {
        id: "ahuna-a",
        site: "ahuna_port",
        site_name: "Ahuna Flank",
        block: 0,
        reward_minor: 50_000,
        term_ic_s: SURVEY_TERM_IC_S,
        revision: 1,
        standing: 10,
        secondary_effects: &[],
    },
    SurveyOffer {
        id: "kerwan-f",
        site: "kerwan_port",
        site_name: "Kerwan Floor",
        block: 5,
        reward_minor: 50_000,
        term_ic_s: SURVEY_TERM_IC_S,
        revision: 1,
        standing: 10,
        secondary_effects: &[],
    },
    SurveyOffer {
        id: "juling-k",
        site: "juling_port",
        site_name: "Juling Shadow",
        block: 10,
        reward_minor: 50_000,
        term_ic_s: SURVEY_TERM_IC_S,
        revision: 1,
        standing: 10,
        secondary_effects: &[],
    },
    SurveyOffer {
        id: "occator-p",
        site: "occator_port",
        site_name: "Occator Rim",
        block: 15,
        reward_minor: 50_000,
        term_ic_s: SURVEY_TERM_IC_S,
        revision: 1,
        standing: 10,
        secondary_effects: &[],
    },
];

#[must_use]
pub fn offers() -> &'static [SurveyOffer] {
    &OFFERS
}

#[must_use]
pub fn offer(id: &str) -> Option<&'static SurveyOffer> {
    OFFERS.iter().find(|row| row.id == id)
}

/// Scoped attachment preflight sees only the exact candidate this synchronous
/// command authored. It is cleared before returning, never persisted or trusted
/// as completed work.
#[derive(Clone, Default)]
pub(crate) struct AttachmentCandidate(Option<SurveyRecord>);

pub(crate) fn attachment_candidate(
    w: &World,
    actor: ObjId,
    contract: ContractId,
) -> Option<SurveyRecord> {
    let row = w.module_state::<AttachmentCandidate>()?.0.as_ref()?;
    (row.pilot == actor && row.contract == contract.0).then(|| row.clone())
}

pub(crate) fn fact_ref(row: &SurveyRecord) -> ExternalRef {
    ExternalRef {
        provider: FACT_PROVIDER.into(),
        kind: FACT_KIND.into(),
        id: standing::fact_id(row).into(),
        revision: Some(row.revision),
    }
}

pub(crate) fn cancel_fact_ref(row: &SurveyRecord) -> ExternalRef {
    ExternalRef {
        kind: CANCEL_FACT_KIND.into(),
        ..fact_ref(row)
    }
}

pub(crate) fn contract_spec(row: &SurveyRecord) -> ContractSpec {
    ContractSpec {
        name: format!("Occator survey: {}", row.offer.key_text()).into(),
        scope: None,
        parties: vec![row.sponsor.clone()],
        considerations: vec![ConsiderationSpec {
            account: AccountId(row.sponsor_account),
            amount: Amount::from_minor(row.reward_minor),
        }],
        outcomes: vec![
            OutcomeTerms {
                name: "survey_logged".into(),
                when: vec![0],
                payouts: vec![PayoutShare {
                    to: AccountId(row.payee),
                    share: Share::Exact(Amount::from_minor(row.reward_minor)),
                }],
                expense_treatment: mush_economy::ExpenseTreatment::None,
                asset_consequences: Vec::new(),
            },
            OutcomeTerms {
                name: "survey_cancelled".into(),
                when: vec![1],
                payouts: vec![PayoutShare {
                    to: AccountId(row.sponsor_account),
                    share: Share::Exact(Amount::from_minor(row.reward_minor)),
                }],
                expense_treatment: mush_economy::ExpenseTreatment::None,
                asset_consequences: Vec::new(),
            },
        ],
        remainder_to: AccountId(row.sponsor_account),
        conditions: vec![
            TypedCondition::Fact {
                fact: fact_ref(row),
            },
            TypedCondition::Fact {
                fact: cancel_fact_ref(row),
            },
        ],
        adjudicator: None,
        evidence: vec![EvidenceKind::Fact],
        deadline: Some(EconomicDeadline {
            clock: EconomicClock::WorldIc,
            at: row.deadline_ic.saturating_add(SETTLEMENT_GRACE_IC),
        }),
        on_expiry: Expiry::Refund,
        visibility: EconomicVisibility::Public,
        roles: ContractRoles {
            author: Some(PrincipalId::Object(row.pilot)),
            payer: Some(row.sponsor.clone()),
            representative: None,
            facilitator: None,
        },
        deterministic: true,
        deliverables: Vec::new(),
    }
}

/// Exact consent before the economy adds its scoped attachment marker.
pub(crate) fn expected_consent(row: &SurveyRecord) -> ConsentSurface {
    let spec = contract_spec(row);
    ConsentSurface {
        fact_consent: None,
        managed: None,
        parties: vec![PrincipalId::Object(row.pilot), row.sponsor.clone()],
        terms: ContractTerms {
            consideration: vec![Consideration {
                from: row.sponsor.clone(),
                account: AccountId(row.sponsor_account),
                amount: Amount::from_minor(row.reward_minor),
            }],
            deliverables: spec.deliverables,
            split: Vec::new(),
            remainder_to: spec.remainder_to,
            on_expiry: spec.on_expiry,
            outcomes: spec.outcomes,
        },
        conditions: spec.conditions,
        deadline: spec.deadline,
        visibility: spec.visibility,
        scope: spec.scope,
        adjudicator: spec.adjudicator,
        evidence: spec.evidence,
    }
}

/// Retained contracts must still carry exactly the authored consent and the
/// pilot's original acceptance; names and arbitrary party membership grant nothing.
pub(crate) fn contract_valid(w: &World, row: &SurveyRecord) -> bool {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(c) = store.snapshot().contract(ContractId(row.contract)) else {
        return false;
    };
    let mut consent = c.consent.clone();
    consent.fact_consent = None;
    c.issuer == PrincipalId::Object(row.pilot)
        && c.amendments == 0
        && c.consent.fact_consent.is_some()
        && c.consent_intact()
        && consent == expected_consent(row)
        && c.acceptances
            .iter()
            .any(|a| a.party == c.issuer && a.consent_hash == c.consent_hash)
}

/// Exact payment authority survives journal-body collection. Completion alone,
/// or settlement of the cancellation outcome, is not paid commissioned work.
pub(crate) fn settlement(w: &World, row: &SurveyRecord) -> Option<(u64, i64)> {
    if row.check().is_err()
        || row.completed.is_none()
        || row.cancelled.is_some()
        || !contract_valid(w, row)
    {
        return None;
    }
    let economy = w.module_state::<EconomyStore>()?;
    let contract = economy.snapshot().contract(ContractId(row.contract))?;
    let ContractState::Settled { transaction } = contract.state else {
        return None;
    };
    if contract.pending.is_some()
        || !contract.acceptances.iter().any(|acceptance| {
            acceptance.party == row.sponsor && acceptance.consent_hash == contract.consent_hash
        })
    {
        return None;
    }
    let key = mush_economy::settle_key(contract.id);
    payment_receipt(
        economy.snapshot(),
        contract.id,
        transaction,
        economy.cold_key(&key).and_then(|cold| cold.record.as_ref()),
        economy.is_frozen(),
        economy.id_allocated(transaction),
    )
}

/// Both receipt locations carry the same engine-owned idempotency document.
/// A present invalid hot receipt never falls back to a more convenient cold one.
fn payment_receipt(
    snapshot: &mush_economy::EconomySnapshot,
    contract: ContractId,
    transaction: mush_economy::TransactionId,
    cold: Option<&mush_economy::IdempotencyRecord>,
    frozen: bool,
    allocated: bool,
) -> Option<(u64, i64)> {
    if frozen || !allocated || snapshot.is_reversed(transaction) {
        return None;
    }
    let key = mush_economy::settle_key(contract);
    let receipt = snapshot.idempotency(&key).or(cold)?;
    (receipt.idempotency == key && receipt.transaction == transaction)
        .then_some((transaction.0, receipt.posted_at))
}

/// An optional invitation can guide work already underway. A free board slot
/// is an opportunity, never a reservation or a promise to fund it later.
pub(crate) fn quest_available(w: &World, actor: ObjId, rows: &[SurveyRecord]) -> bool {
    let Some(account) = crate::port::licence::gateway_account(w, actor) else {
        return false;
    };
    if rows.iter().any(|row| row.check().is_err())
        || w.module_state::<EconomyStore>()
            .is_none_or(|economy| economy.is_frozen())
    {
        return false;
    }
    let now = w.world_ic_now().at;
    let unfinished = rows.iter().find(|row| {
        row.account == account && row.completed.is_none() && !contract_replaceable(w, row)
    });
    if let Some(row) = unfinished {
        return row.pilot == actor
            && row.cancelled.is_none()
            && row.deadline_ic > now
            && contract_active(w, row);
    }
    if !mush_economy::has_fact_provider(w, FACT_PROVIDER)
        || w.module_state::<PortHandles>()
            .is_none_or(|handles| handles.survey_accept.is_none())
        || crate::port::credit::own_account(w, actor).is_none()
    {
        return false;
    }
    let Some((_, sponsor_account)) = sponsor(w) else {
        return false;
    };
    let available = w
        .module_state::<EconomyStore>()
        .and_then(|economy| economy.snapshot().account(sponsor_account))
        .and_then(|account| account.available())
        .map(|amount| amount.minor());
    offers().iter().any(|offer| {
        available.is_some_and(|funds| funds >= offer.reward_minor)
            && site_available(w, offer)
            && rows
                .iter()
                .find(|row| row.offer.as_str() == offer.id)
                .is_none_or(|row| contract_replaceable(w, row))
    })
}

/// Prefetch the forever-retained engine receipt. Unknown cold keys fail closed
/// until the keyed read lands; this never posts or replays a payment.
fn refresh_receipt(ctx: &mut Ctx<'_>, row: &SurveyRecord) {
    if row.completed.is_none() || !contract_valid(ctx.w, row) {
        return;
    }
    let settled = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|economy| economy.snapshot().contract(ContractId(row.contract)))
        .is_some_and(|contract| {
            contract.pending.is_none() && matches!(contract.state, ContractState::Settled { .. })
        });
    if settled {
        let _ = mush_economy::resolve_idempotency(
            ctx,
            &mush_economy::settle_key(ContractId(row.contract)),
        );
    }
}

pub(crate) fn contract_active(w: &World, row: &SurveyRecord) -> bool {
    if !contract_valid(w, row) {
        return false;
    }
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(c) = store.snapshot().contract(ContractId(row.contract)) else {
        return false;
    };
    if !c.state.is_live()
        || c.pending.is_some()
        || !c
            .acceptances
            .iter()
            .any(|a| a.party == row.sponsor && a.consent_hash == c.consent_hash)
    {
        return false;
    }
    let held = c.escrow.iter().try_fold(0_i64, |total, id| {
        let hold = store.snapshot().hold(*id)?;
        if hold.account != AccountId(row.sponsor_account) || !hold.status.is_held() {
            return None;
        }
        total.checked_add(hold.amount.minor())
    });
    held == Some(row.reward_minor)
}

pub(crate) fn contract_replaceable(w: &World, row: &SurveyRecord) -> bool {
    if row.completed.is_some() || !contract_valid(w, row) {
        return false;
    }
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(c) = store.snapshot().contract(ContractId(row.contract)) else {
        return false;
    };
    (matches!(c.state, ContractState::Cancelled | ContractState::Expired)
        || (row.cancelled.is_some() && matches!(c.state, ContractState::Settled { .. })))
        && c.pending.is_none()
        && c.escrow.iter().all(|id| {
            store
                .snapshot()
                .hold(*id)
                .is_some_and(|h| !h.status.is_held())
        })
}

pub(crate) fn records(ctx: &impl Reads) -> Result<Vec<SurveyRecord>, String> {
    let handles = ctx
        .world()
        .module_state::<PortHandles>()
        .ok_or(UNAVAILABLE)?;
    let mut result = Vec::new();
    for offer in offers() {
        let key = SurveyKey::parse(offer.id).ok_or(UNAVAILABLE)?;
        if let Some(row) = ctx
            .record(&handles.families.surveys, &key)
            .map_err(|_| UNAVAILABLE)?
        {
            row.check().map_err(|_| UNAVAILABLE)?;
            if row.offer != key {
                return Err(UNAVAILABLE.into());
            }
            result.push(row.clone());
        }
    }
    Ok(result)
}

fn sponsor(w: &World) -> Option<(PrincipalId, AccountId)> {
    let port = crate::port::coop::programme_port(w)?;
    let org = port.map.orgs.get(&CanonicalId::new("occator").ok()?)?;
    let principal = PrincipalId::Organization(OrgId(org.org));
    let account = AccountId(org.account?);
    let funds = w
        .module_state::<EconomyStore>()?
        .snapshot()
        .account(account)?;
    (funds.owner == principal
        && funds.status == AccountStatus::Active
        && funds.instrument.as_str() == crate::economy::CREDIT)
        .then_some((principal, account))
}

fn site_available(w: &World, offer: &SurveyOffer) -> bool {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return false;
    };
    let (Ok(pack), Ok(site)) = (
        CanonicalId::new(crate::definitions::content::LANE_PACK),
        CanonicalId::new(offer.site),
    ) else {
        return false;
    };
    matches!(store.port_map(&pack, &site), crate::port::PortMapState::Present(map) if map.site.is_some())
}

/// **Whether an offer's commission is still open, read from the economy alone** (doc 48 cut EX.5):
/// a board reads the world, and the commissions are typed action state a market verb cannot
/// read, so the board asks the economy. A commission's contract names the offer in its logged
/// fact's id (`<offer>/<contract>…`): one still live means it is taken, and one settled on the
/// logged fact means it was done and paid, which never reopens. A cancelled or expired one, or
/// one settled on the cancellation, leaves it open again.
fn open_on_board(w: &World, offer: &SurveyOffer, sponsor: &PrincipalId) -> bool {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    open_on_board_in_snapshot(store.snapshot(), offer, sponsor)
}

fn open_on_board_in_snapshot(
    snapshot: &mush_economy::EconomySnapshot,
    offer: &SurveyOffer,
    sponsor: &PrincipalId,
) -> bool {
    let prefix = format!("{}/", offer.id);
    // The sponsor is a party to each of these. A finished one counts too, so all of theirs are read.
    !snapshot.contracts_of(sponsor, true).any(|c| {
        // M15: only a commission issued by or accepted by `sponsor` (Occator) can close/hide an
        // offer on the board; a player's self-accepted 1-party contract naming the fact prefix
        // must never hide Occator's board listings.
        let sponsored = c.issuer == *sponsor
            || (c.consent.parties.contains(sponsor)
                && c.acceptances
                    .iter()
                    .any(|a| a.party == *sponsor && a.consent_hash == c.consent_hash));
        let names_offer = sponsored
            && matches!(
                c.consent.conditions.first(),
                Some(TypedCondition::Fact { fact })
                    if fact.provider == FACT_PROVIDER
                        && fact.kind == FACT_KIND
                        && fact.id.starts_with(&prefix)
            );
        names_offer
            && (c.state.is_live()
                || (matches!(c.state, ContractState::Settled { .. })
                    && c.satisfied.first().is_some_and(Option::is_some)))
    })
}

/// Whether `offer` is on Occator's board now.
fn is_posted(w: &World, offer: &SurveyOffer, occator: &PrincipalId) -> bool {
    site_available(w, offer) && open_on_board(w, offer, occator)
}

/// **Occator's open commissions on `venue`'s board** (doc 48 cut EX.5, Q-48-12): each offer still
/// open, on the board of the programme port where Occator commissions. The term runs from
/// acceptance (Q-48-58): the contract is written when the pilot takes it.
#[must_use]
pub fn services(w: &World, venue: &mush_market::MarketId) -> Vec<mush_market::Service> {
    let Some(port) = crate::port::coop::programme_port(w) else {
        return Vec::new();
    };
    if port.def.venue.as_str() != venue.as_str() {
        return Vec::new();
    }
    let Some((occator, _)) = sponsor(w) else {
        return Vec::new();
    };
    let instrument = mush_economy::InstrumentId::new(crate::economy::CREDIT);
    let poster_name = crate::surface::retrieval::principal_name(w, &occator);
    offers()
        .iter()
        .filter(|offer| is_posted(w, offer, &occator))
        .map(|offer| mush_market::Service {
            kind: mush_market::ServiceKind::Survey,
            side: mush_market::ServiceSide::Wanted,
            venue: venue.clone(),
            poster: occator.clone(),
            poster_name: poster_name.clone().into(),
            subject: format!(
                "fresh soundings of {} block {}",
                offer.site_name,
                char::from(b'A' + offer.block)
            )
            .into(),
            pay: Amount::from_minor(offer.reward_minor),
            instrument: instrument.clone(),
            negotiable: false,
            // Occator's reward is in escrow, and the pilot stakes nothing.
            bond: None,
            term: mush_market::ServiceTerm::FromAcceptance {
                ic_secs: offer.term_ic_s,
            },
            contract: None,
            take: format!("{TAKE}{}", offer.id).into(),
        })
        .collect()
}

/// The market whose board has the commission `id`, or `None` while it is on none.
pub(crate) fn board_of(w: &World, id: &str) -> Option<String> {
    let port = crate::port::coop::programme_port(w)?;
    let (occator, _) = sponsor(w)?;
    let posted = is_posted(w, offer(id)?, &occator);
    posted.then(|| port.def.venue.as_str().to_owned())
}

/// The command that takes an offer, before its name.
const TAKE: &str = "+survey/accept ";

/// The offer that [`services`] put on the board as `service`.
pub(crate) fn offer_on_board(service: &mush_market::Service) -> Option<&'static SurveyOffer> {
    service.take.strip_prefix(TAKE).and_then(offer)
}

/// **The commission that `+survey/accept` would file for `actor` now**, or the line it refuses with.
pub(crate) fn plan(
    ctx: &impl Reads,
    actor: ObjId,
    offer: &SurveyOffer,
) -> Result<SurveyRecord, String> {
    let w = ctx.world();
    if !mush_economy::has_fact_provider(w, FACT_PROVIDER) || !site_available(w, offer) {
        return Err(UNAVAILABLE.into());
    }
    let handles = w.module_state::<PortHandles>().ok_or(UNAVAILABLE)?;
    if handles.survey_accept.is_none() {
        return Err(UNAVAILABLE.into());
    }
    let account = crate::port::licence::gateway_account(w, actor).ok_or(NO_ACCOUNT)?;
    let payee = crate::port::credit::own_account(w, actor)
        .ok_or(NO_ACCOUNT)?
        .id;
    for row in records(ctx)? {
        if row.offer.key_text() == offer.id && !contract_replaceable(w, &row) {
            return Err(TAKEN.into());
        }
        if row.account == account && row.completed.is_none() && !contract_replaceable(w, &row) {
            return Err(BUSY.into());
        }
    }
    let (sponsor, sponsor_account) = sponsor(w).ok_or(UNAVAILABLE)?;
    let economy = w.module_state::<EconomyStore>().ok_or(UNAVAILABLE)?;
    if economy.is_frozen() {
        return Err(UNAVAILABLE.into());
    }
    if economy
        .snapshot()
        .account(sponsor_account)
        .and_then(|a| a.available())
        .is_none_or(|a| a.minor() < offer.reward_minor)
    {
        return Err(UNFUNDED.into());
    }
    mush_economy::may_offer_contract(w, &PrincipalId::Object(actor), &sponsor)
        .map_err(|error| NO_ROOM.replace("{why}", &error.to_string()))?;
    let now = w.world_ic_now().at;
    let standing = Some(standing::capture(w, offer, &sponsor)?);
    let row = SurveyRecord {
        schema: crate::surface::survey::SURVEY_SCHEMA,
        offer: SurveyKey::parse(offer.id).ok_or(UNAVAILABLE)?,
        revision: offer.revision,
        account,
        pilot: actor,
        sponsor,
        sponsor_account: sponsor_account.0,
        payee: payee.0,
        contract: economy.peek_next_contract(),
        site: CanonicalId::new(offer.site).map_err(|_| UNAVAILABLE)?,
        block: offer.block,
        reward_minor: offer.reward_minor,
        accepted_ic: now,
        deadline_ic: now.checked_add(offer.term_ic_s).ok_or(UNAVAILABLE)?,
        coverage: [0; 32],
        completed: None,
        cancelled: None,
        standing,
    };
    row.check().map_err(|_| UNAVAILABLE)?;
    Ok(row)
}

/// **The pockets in an offer's block** (doc 32 cut S.1): its site's scheme's, 256 on every
/// shipped site. A record's coverage holds 256 (`crate::surface::survey::SurveyRecord`), so
/// commissions are authored on shipped sites only, and a sounding on any other credits none.
pub(crate) fn block_pocket_count(w: &World, offer: &SurveyOffer) -> i64 {
    CanonicalId::new(offer.site).map_or(
        crate::surface::address::Scheme::SHIPPED.pockets_in_block(),
        |site| crate::surface::chart::site_scheme(w, &site).pockets_in_block(),
    )
}

/// Whether the reward of `row` was paid, or came back to Occator.
fn is_settled(w: &World, row: &SurveyRecord) -> bool {
    w.module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().contract(ContractId(row.contract)))
        .is_some_and(|c| matches!(c.state, ContractState::Settled { .. }))
}

/// Whether `row` still keeps its offer from everybody else, unpaid.
pub(crate) fn is_under_way(w: &World, row: &SurveyRecord) -> bool {
    !contract_replaceable(w, row) && !is_settled(w, row)
}

/// **Where a commission under way stands with its pilot**: a word for a panel, and the one that
/// `+survey` prints.
pub(crate) fn standing_of(w: &World, row: &SurveyRecord) -> (&'static str, &'static str) {
    let contract = w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().contract(ContractId(row.contract)));
    if !contract_valid(w, row) {
        ("needs_review", "contract needs staff review")
    } else if matches!(
        contract.map(|c| c.state),
        Some(ContractState::Cancelled | ContractState::Expired)
    ) {
        ("ended", "contract ended; refund pending")
    } else if row.cancelled.is_some() {
        ("canceled", "canceled; refund pending")
    } else if row.completed.is_some() {
        ("logged", "survey logged; settlement pending")
    } else if w.world_ic_now().at > row.deadline_ic {
        (
            "overdue",
            "work deadline passed; awaiting expiry and refund",
        )
    } else if contract_active(w, row) {
        ("funded", "reward escrowed")
    } else {
        ("awaiting_funds", "waiting for funding")
    }
}

fn say(ctx: &mut Ctx<'_>, line: impl Into<String>) {
    ctx.out.sys_to_actor(ctx.actor, "tacsim", line);
}

fn show(ctx: &mut Ctx<'_>, id: Option<&str>) -> Result<(), CmdError> {
    let rows = records(ctx).map_err(CmdError::msg)?;
    if id.is_some_and(|id| offer(id).is_none()) {
        return Err(CmdError::msg(SURVEY_USAGE));
    }
    say(
        ctx,
        "Occator survey commissions — one payment per entry; one active commission per account.",
    );
    for offer in offers().iter().filter(|o| id.is_none_or(|id| o.id == id)) {
        let row = rows.iter().find(|r| r.offer.key_text() == offer.id);
        let pockets = block_pocket_count(ctx.w, offer);
        let state = match row {
            None => "open".to_owned(),
            Some(row) if contract_replaceable(ctx.w, row) => "open".to_owned(),
            Some(row) if is_settled(ctx.w, row) => "completed and paid".to_owned(),
            Some(row) if row.pilot != ctx.actor => "taken".to_owned(),
            Some(row) => format!(
                "yours: {}/{pockets} pockets; {}; due {}",
                row.covered(),
                standing_of(ctx.w, row).1,
                crate::port::licence::ic_stamp(row.deadline_ic)
            ),
        };
        let reward = crate::port::coop::money_minor(ctx, offer.reward_minor);
        say(
            ctx,
            format!(
                "{}: {}, block {} — {reward}, {} IC days; {state}.",
                offer.id,
                offer.site_name,
                char::from(b'A' + offer.block),
                offer.term_ic_s / 86_400
            ),
        );
        if state == "open" {
            let terms = format!("+survey/accept {}", offer.id);
            let line = format!("  For its terms, type: {terms}");
            // Marked for one entry only: a mark makes a button, and the list would push
            // the player's live offers out of the bar.
            let offered: &[String] = if id.is_some() { &[terms] } else { &[] };
            ctx.out.offer_to_actor(ctx.actor, "tacsim", &line, offered);
            if id.is_some() {
                crate::panel_offers::survey_read(ctx, offer.id);
            }
        }
        if id.is_some() {
            say(
                ctx,
                "Sound all four fields of the block (NW, NE, SW, SE). Both sound and sound quiet count, including a fill plan; scans, cores and earlier readings do not. Your chart stays yours.",
            );
            let terms = row
                .filter(|row| !contract_replaceable(ctx.w, row))
                .and_then(|row| row.standing.clone())
                .or_else(|| {
                    row.is_none_or(|row| contract_replaceable(ctx.w, row))
                        .then(|| sponsor(ctx.w))
                        .flatten()
                        .and_then(|(sponsor, _)| standing::capture(ctx.w, offer, &sponsor).ok())
                });
            if let Some(terms) = terms {
                say(ctx, standing::line(ctx.w, &terms));
            }
        }
    }
    Ok(())
}

fn accept(ctx: &mut Ctx<'_>, id: &str, go: bool) -> Result<(), CmdError> {
    let offer = offer(id).ok_or_else(|| CmdError::msg(SURVEY_USAGE))?;
    if go {
        crate::port::relationships::reconcile(ctx).map_err(CmdError::msg)?;
    }
    let row = plan(ctx, ctx.actor, offer).map_err(CmdError::msg)?;
    if !go {
        let pockets = block_pocket_count(ctx.w, offer);
        let reward = crate::port::coop::money_minor(ctx, row.reward_minor);
        let line = format!(
            "Occator offers {reward} for fresh detailed soundings of all {pockets} pockets in {} block {}, within {} IC days. Funding follows once the filing lands. To accept it, type: +survey/accept {id} go",
            offer.site_name,
            char::from(b'A' + offer.block),
            offer.term_ic_s / 86_400
        );
        // Not marked as an offer: this line answers the command a button sends, so
        // a button made from it would only ask the same question again.
        say(ctx, line);
        if let Some(terms) = &row.standing {
            say(ctx, standing::preview_line(ctx.w, terms));
        }
        return Ok(());
    }
    let action = ctx
        .w
        .module_state::<PortHandles>()
        .and_then(|h| h.survey_accept.clone())
        .ok_or_else(|| CmdError::msg(UNAVAILABLE))?;
    let key = crate::surface::survey::accept_key(id, row.contract)
        .ok_or_else(|| CmdError::msg(UNAVAILABLE))?;
    ctx.w
        .module_state_mut::<AttachmentCandidate>()
        .ok_or_else(|| CmdError::msg(UNAVAILABLE))?
        .0 = Some(row.clone());
    let offered = mush_economy::offer_contract(ctx, contract_spec(&row));
    if let Some(candidate) = ctx.w.module_state_mut::<AttachmentCandidate>() {
        candidate.0 = None;
    }
    let contract = offered.map_err(|error| {
        tracing::warn!(%error, "survey commission could not be offered");
        CmdError::msg(UNAVAILABLE)
    })?;
    if contract.0 != row.contract
        || !matches!(
            mush_economy::accept_contract(ctx, contract),
            Ok(AcceptOutcome::Accepted { .. })
        )
    {
        let _ = mush_economy::cancel_contract(ctx, contract);
        ctx.out.pin_deferred();
        return Err(CmdError::msg(UNAVAILABLE));
    }
    let standing_line = row
        .standing
        .as_ref()
        .map(|terms| standing::line(ctx.w, terms));
    if let Err(error) = crate::surface::survey::put_order(ctx, row) {
        tracing::warn!(%error, "survey commission could not be queued");
        let _ = mush_economy::cancel_contract(ctx, contract);
        ctx.out.pin_deferred();
        return Err(CmdError::msg(UNAVAILABLE));
    }
    ctx.submit_authoritative(
        action,
        mush_core::PerceivedRef::SelfActor,
        Vec::new(),
        serde_json::json!({"offer": id, "contract": contract.0}),
        key,
    );
    say(
        ctx,
        format!(
            "Survey commission {id} filed as contract #{}. Occator reserves the reward once the filing lands; +survey {id} shows progress.",
            contract.0
        ),
    );
    if let Some(line) = standing_line {
        say(ctx, line);
    }
    Ok(())
}

/// **Whether `+survey/cancel` takes `row` from `actor` now.**
///
/// # Errors
///
/// The line the verb would answer.
pub(crate) fn may_cancel(w: &World, actor: ObjId, row: &SurveyRecord) -> Result<(), &'static str> {
    if row.pilot == actor
        && row.completed.is_none()
        && row.cancelled.is_none()
        && contract_valid(w, row)
        && !contract_replaceable(w, row)
    {
        return Ok(());
    }
    Err(NOT_YOURS)
}

fn cancel(ctx: &mut Ctx<'_>, id: &str, go: bool) -> Result<(), CmdError> {
    let row = records(ctx)
        .map_err(CmdError::msg)?
        .into_iter()
        .find(|r| r.offer.key_text() == id)
        .ok_or_else(|| CmdError::msg(NOT_YOURS))?;
    may_cancel(ctx.w, ctx.actor, &row).map_err(CmdError::msg)?;
    if !go {
        say(
            ctx,
            format!(
                "Cancel {id} and return its reserved reward to Occator. To confirm, type: +survey/cancel {id} go"
            ),
        );
        return Ok(());
    }
    if contract_active(ctx.w, &row) {
        let action = ctx
            .w
            .module_state::<PortHandles>()
            .and_then(|h| h.survey_cancel.clone())
            .ok_or_else(|| CmdError::msg(UNAVAILABLE))?;
        let key = crate::surface::survey::cancel_key(id, row.contract)
            .ok_or_else(|| CmdError::msg(UNAVAILABLE))?;
        ctx.submit_authoritative(
            action,
            mush_core::PerceivedRef::SelfActor,
            Vec::new(),
            serde_json::json!({"offer": id, "contract": row.contract}),
            key,
        );
        say(
            ctx,
            format!(
                "Cancellation of {id} filed. Its reward returns to Occator once the cancellation lands and settles."
            ),
        );
        return Ok(());
    }
    match mush_economy::cancel_contract(ctx, ContractId(row.contract)) {
        Ok(true) => say(
            ctx,
            format!(
                "Commission {id} canceled. Any reserved reward returns to Occator when its refund settles."
            ),
        ),
        Ok(false) => say(
            ctx,
            format!("Commission {id} is ending; its refund is still pending."),
        ),
        Err(error) => {
            tracing::warn!(%error, "survey cancellation refused");
            return Err(CmdError::msg(UNAVAILABLE));
        }
    }
    Ok(())
}

pub(crate) fn survey_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(TacsimStore::enabled)
    {
        return Err(CmdError::msg(crate::commands::NOT_ENABLED));
    }
    let raw = ctx.args.raw().trim().to_ascii_lowercase();
    let words: Vec<_> = raw.split_whitespace().collect();
    if ctx.switches.has("accept") || ctx.switches.has("cancel") {
        if ctx.switches.has("accept") && ctx.switches.has("cancel") {
            return Err(CmdError::msg(SURVEY_USAGE));
        }
        let (id, go) = match words.as_slice() {
            [id] => (*id, false),
            [id, "go"] => (*id, true),
            _ => return Err(CmdError::msg(SURVEY_USAGE)),
        };
        if ctx.switches.has("accept") {
            accept(ctx, id, go)
        } else {
            cancel(ctx, id, go)
        }
    } else {
        match words.as_slice() {
            [] | ["board"] => show(ctx, None),
            [id] => show(ctx, Some(id)),
            _ => Err(CmdError::msg(SURVEY_USAGE)),
        }
    }
}

/// Funding follows durable acceptance. An orphaned offer has no survey row and
/// can never debit Occator. Refused funding remains retryable until its deadline.
pub(crate) fn tick(ctx: &mut Ctx<'_>) {
    let Ok(rows) = records(ctx) else {
        return;
    };
    for row in rows {
        refresh_receipt(ctx, &row);
        crate::surface::survey::forget_order(ctx.w, row.pilot, row.contract);
        if let Err(error) = standing::reconcile(ctx, &row) {
            tracing::warn!(contract = row.contract, %error, "survey standing awaits reconciliation");
        }
        if row.completed.is_some()
            || ctx.w.world_ic_now().at > row.deadline_ic
            || !contract_valid(ctx.w, &row)
        {
            continue;
        }
        let offered = ctx
            .w
            .module_state::<EconomyStore>()
            .and_then(|s| s.snapshot().contract(ContractId(row.contract)))
            .is_some_and(|c| c.state == ContractState::Offered && c.pending.is_none());
        if !offered {
            continue;
        }
        if let Ok(AcceptOutcome::Accepted { .. }) =
            mush_economy::accept_contract_as(ctx, ContractId(row.contract), &row.sponsor)
        {
            let reward = crate::port::coop::money_minor(ctx, row.reward_minor);
            ctx.out.sys_to_actor(
                row.pilot,
                "tacsim",
                format!(
                    "Occator has escrowed {reward} for survey {}.",
                    row.offer.key_text()
                ),
            );
        }
    }
}

#[cfg(test)]
mod payment_tests {
    use super::*;
    use mush_economy::{EconomySnapshot, IdempotencyRecord, TransactionId};

    /// Owner rule, 2026-11-04: a survey's deadline waits on its pilot, so every shipped
    /// offer allows at least 28 IC days.
    #[test]
    fn every_survey_offer_runs_at_least_28_ic_days() {
        assert_eq!(SURVEY_TERM_IC_S, 2_419_200);
        for offer in offers() {
            assert!(offer.term_ic_s >= 28 * 86_400, "{}", offer.id);
        }
    }

    #[test]
    fn survey_payment_accepts_hot_or_cold_exact_receipts_and_rejects_invalid_money() {
        let contract = ContractId(7);
        let transaction = TransactionId(13);
        let receipt = IdempotencyRecord {
            idempotency: mush_economy::settle_key(contract),
            plan_hash: [1; 32],
            transaction,
            posted_at: 100,
        };
        let mut hot = EconomySnapshot::new();
        hot.put_idempotency(receipt.clone());
        let cold = EconomySnapshot::new();
        assert_eq!(
            payment_receipt(&hot, contract, transaction, None, false, true),
            Some((13, 100))
        );
        assert_eq!(
            payment_receipt(&cold, contract, transaction, Some(&receipt), false, true),
            Some((13, 100))
        );
        assert!(payment_receipt(&cold, contract, transaction, None, false, true).is_none());
        for snapshot in [&hot, &cold] {
            assert!(
                payment_receipt(snapshot, contract, transaction, Some(&receipt), true, true)
                    .is_none()
            );
            assert!(
                payment_receipt(
                    snapshot,
                    contract,
                    transaction,
                    Some(&receipt),
                    false,
                    false
                )
                .is_none()
            );
            assert!(
                payment_receipt(
                    snapshot,
                    contract,
                    TransactionId(14),
                    Some(&receipt),
                    false,
                    true
                )
                .is_none()
            );
        }
        let mut wrong = receipt.clone();
        wrong.idempotency = mush_economy::refund_key(contract);
        assert!(payment_receipt(&cold, contract, transaction, Some(&wrong), false, true).is_none());
        wrong = receipt.clone();
        wrong.transaction = TransactionId(14);
        assert!(payment_receipt(&cold, contract, transaction, Some(&wrong), false, true).is_none());
        hot.put_idempotency(wrong);
        assert!(
            payment_receipt(&hot, contract, transaction, Some(&receipt), false, true).is_none()
        );
        hot.put_idempotency(receipt.clone());
        hot.mark_reversed(transaction);
        assert!(
            payment_receipt(&hot, contract, transaction, Some(&receipt), false, true).is_none()
        );
        let mut cold_reversed = cold;
        cold_reversed.mark_reversed(transaction);
        assert!(
            payment_receipt(
                &cold_reversed,
                contract,
                transaction,
                Some(&receipt),
                false,
                true
            )
            .is_none()
        );
    }

    /// **M15**: a player's self-accepted 1-party `@contract` referencing `tacsim.survey` /
    /// `survey.logged` must not hide Occator's survey commissions from the board; only a contract
    /// issued by or accepted by Occator (`sponsor`) closes the offer on the board.
    #[test]
    fn m15_player_one_party_contract_cannot_hide_occator_survey_offer() {
        use smol_str::SmolStr;
        let offer = &offers()[0];
        let occator = PrincipalId::Organization(mush_org::OrgId(10));
        let attacker = PrincipalId::Object(ObjId(77));
        let make_contract = |id: u64,
                             issuer: PrincipalId,
                             parties: Vec<PrincipalId>,
                             acceptors: Vec<PrincipalId>,
                             state: ContractState| {
            let consent = ConsentSurface {
                fact_consent: None,
                managed: None,
                parties,
                terms: ContractTerms {
                    consideration: Vec::new(),
                    deliverables: Vec::new(),
                    split: Vec::new(),
                    remainder_to: AccountId(1),
                    on_expiry: Expiry::Refund,
                    outcomes: Vec::new(),
                },
                conditions: vec![TypedCondition::Fact {
                    fact: mush_economy::ExternalRef {
                        provider: SmolStr::new_static(FACT_PROVIDER),
                        kind: SmolStr::new_static(FACT_KIND),
                        id: SmolStr::new(format!("{}/{id}", offer.id)),
                        revision: None,
                    },
                }],
                deadline: None,
                visibility: EconomicVisibility::Public,
                scope: None,
                adjudicator: None,
                evidence: Vec::new(),
            };
            let hash = mush_economy::consent_hash(&issuer, &consent);
            let acceptances = acceptors
                .into_iter()
                .map(|party| mush_economy::Acceptance {
                    party,
                    consent_hash: hash,
                    at: 100,
                })
                .collect();
            mush_economy::EconomicContract {
                id: ContractId(id),
                issuer,
                name: SmolStr::new_static("spoof"),
                consent_hash: hash,
                consent,
                acceptances,
                satisfied: vec![None],
                escrow: Vec::new(),
                state,
                settle_attempts: 0,
                created_at: 100,
                amendments: 0,
                generation_started_at: 100,
                disputed_at: None,
                canon_published: None,
                roster_locked: true,
                deposits: Vec::new(),
                agreements: Vec::new(),
                pending: None,
                roles: ContractRoles::default(),
                real_deadline_extension_secs: 0,
                paused_real_remaining_secs: None,
                revision: 1,
            }
        };

        let mut snap = EconomySnapshot::new();
        // 1. Self-accepted 1-party Active contract by attacker: offer stays OPEN.
        snap.put_contract(make_contract(
            1,
            attacker.clone(),
            vec![attacker.clone()],
            vec![attacker.clone()],
            ContractState::Active,
        ));
        assert!(
            open_on_board_in_snapshot(&snap, offer, &occator),
            "1-party player contract must not hide Occator's survey offer"
        );

        // 2. 2-party contract naming Occator without Occator's acceptance: offer stays OPEN.
        snap.put_contract(make_contract(
            2,
            attacker.clone(),
            vec![attacker.clone(), occator.clone()],
            vec![attacker.clone()],
            ContractState::Active,
        ));
        assert!(
            open_on_board_in_snapshot(&snap, offer, &occator),
            "contract without Occator's acceptance must not hide Occator's survey offer"
        );

        // 3. Genuine 2-party Active contract accepted by Occator: offer is now taken (not open).
        snap.put_contract(make_contract(
            3,
            attacker.clone(),
            vec![attacker.clone(), occator.clone()],
            vec![attacker, occator.clone()],
            ContractState::Active,
        ));
        assert!(
            !open_on_board_in_snapshot(&snap, offer, &occator),
            "genuine Occator-accepted commission must mark offer taken on board"
        );
    }
}
