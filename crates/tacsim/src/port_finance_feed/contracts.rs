//! The `contracts` section of `port.finance`.

use std::cmp::Reverse;

use mush_core::World;
use mush_economy::{
    ContractState, EconomicContract, EconomicVisibility, EconomySnapshot, EconomyStore,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::whose_json;
use crate::port_feed_wire::{Reader, Share, capped, deadline_json, merged};

/// Maximum contracts included in one frame.
pub(super) const MAX_CONTRACTS: usize = 48;

fn contract_state_label(state: &ContractState) -> &'static str {
    match state {
        ContractState::Draft => "draft",
        ContractState::Offered => "offered",
        ContractState::Active => "active",
        ContractState::ReadyToSettle => "ready_to_settle",
        ContractState::Settled { .. } => "settled",
        ContractState::Disputed => "disputed",
        ContractState::Cancelled => "canceled",
        ContractState::Expired => "expired",
    }
}

fn visibility_label(vis: &EconomicVisibility) -> &'static str {
    match vis {
        EconomicVisibility::Parties => "parties",
        EconomicVisibility::Staff => "staff",
        EconomicVisibility::Public => "public",
        EconomicVisibility::Audience { .. } => "audience",
    }
}

/// Every contract the reader is a party to, with the party they are or act for: live before
/// finished, then by [`Share`], the newest first.
pub(super) fn contracts_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
    include_terminal: bool,
) -> Vec<(&'a PrincipalId, &'a EconomicContract)> {
    let is_staff = mush_atlas::is_staff(w, reader.actor);
    let contracts: Vec<&EconomicContract> = match reader.parties(w) {
        Some(parties) => parties
            .iter()
            .flat_map(|party| economy.contracts_of(party, include_terminal))
            .collect(),
        None if include_terminal => economy.contracts().collect(),
        None => economy.live_contracts().collect(),
    };
    let mut seen: Vec<(Share, &PrincipalId, &EconomicContract)> = contracts
        .into_iter()
        .filter(|c| include_terminal || !c.state.is_terminal())
        .filter(|c| is_staff || !matches!(c.consent.visibility, EconomicVisibility::Staff))
        .filter_map(|c| {
            let parties = c.consent.parties.iter();
            let (share, party) = parties
                .filter_map(|p| Some((reader.share(w, p)?, p)))
                .min_by_key(|(share, _)| *share)?;
            Some((share, party, c))
        })
        .collect();
    seen.sort_by_key(|(share, _, c)| (c.state.is_terminal(), *share, Reverse(c.id.0)));
    // One between two that are both the reader's came from both.
    seen.dedup_by_key(|(_, _, c)| c.id);
    seen.into_iter().map(|(_, party, c)| (party, c)).collect()
}

pub(super) fn build_contracts_json(w: &World, reader: Reader, include_terminal: bool) -> Value {
    let seen = w
        .module_state::<EconomyStore>()
        .map_or_else(Vec::new, |economy| {
            contracts_in_view(w, economy.snapshot(), reader, include_terminal)
        });
    capped(seen, MAX_CONTRACTS, |(party, c)| {
        let conditions_satisfied = c.satisfied.iter().filter(|s| s.is_some()).count();
        let contract = json!({
            "id": c.id.0,
            "name": c.name.as_str(),
            "state": contract_state_label(&c.state),
            "is_terminal": c.state.is_terminal(),
            "visibility": visibility_label(&c.consent.visibility),
            "accepted_count": c.acceptances.len(),
            "party_count": c.consent.parties.len(),
            "conditions_total": c.consent.conditions.len(),
            "conditions_satisfied": conditions_satisfied,
            "escrow_hold_count": c.escrow.len(),
            "deadline": c.consent.deadline.map(deadline_json),
        });
        merged(contract, whose_json(w, party))
    })
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_economy::AccountId;
    use smol_str::SmolStr;

    pub(crate) fn contract_of(
        id: u64,
        party: PrincipalId,
        state: ContractState,
    ) -> EconomicContract {
        let consent = mush_economy::ConsentSurface {
            fact_consent: None,
            managed: None,
            parties: vec![party.clone()],
            terms: mush_economy::ContractTerms {
                consideration: Vec::new(),
                deliverables: Vec::new(),
                split: Vec::new(),
                remainder_to: AccountId(1),
                on_expiry: mush_economy::Expiry::Refund,
                outcomes: Vec::new(),
            },
            conditions: Vec::new(),
            deadline: None,
            visibility: EconomicVisibility::Parties,
            scope: None,
            adjudicator: None,
            evidence: Vec::new(),
        };
        EconomicContract {
            id: mush_economy::ContractId(id),
            issuer: party.clone(),
            name: SmolStr::new("a job"),
            consent_hash: mush_economy::consent_hash(&party, &consent),
            consent,
            acceptances: Vec::new(),
            satisfied: Vec::new(),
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
            roles: mush_economy::ContractRoles::default(),
            real_deadline_extension_secs: 0,
            paused_real_remaining_secs: None,
            revision: 1,
        }
    }
}
